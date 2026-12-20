// Integration tests, real HTTP: bearer tokens against the demonstration API's protected endpoint.
// Tokens are signed with a key pair made for this run; the API validates them against its local key set.
// This exercises the API's checks and the client's mapping of 401 and 403. It is not Microsoft Entra ID.

import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { fetchTransport } from '../../src/adapters/fetchTransport';
import { ApiClient } from '../../src/services/apiClient';
import { Result } from '../../src/services/errors';
import { HttpTransport } from '../../src/services/http';
import { isItemPage, ItemPage } from '../../src/services/validation';
import { claims, createKeys, signHs256WithPublicKey, signRs256, AUDIENCE, ISSUER, SCOPE } from '../support/tokens';
import { RunningApi, startDemoApi, withBearer } from '../support/demoApi';

describe('protected API over HTTP', () => {
  const keys = createKeys('k1');
  let api: RunningApi;

  before(async () => {
    api = await startDemoApi({
      allowedOrigin: 'https://contoso.sharepoint.com', jwks: keys.jwks,
      issuer: ISSUER, audience: AUDIENCE, requiredScope: SCOPE
    });
  });
  after(async () => { await api.close(); });

  const call = (transport: HttpTransport): Promise<Result<ItemPage>> =>
    new ApiClient(transport, { timeoutMs: 2000 }).getJson(`${api.url}/api/protected/items?pageSize=5`, isItemPage);
  const withToken = (token: string): Promise<Result<ItemPage>> => call(withBearer(fetchTransport(), token));

  const expectInvalidToken = async (token: string): Promise<void> => {
    const result = await withToken(token);
    assert.ok(!result.ok && result.error.kind === 'unauthorized');
    assert.match(result.error.challenge || '', /^Bearer realm="demo-api", error="invalid_token"/);
  };

  test('200 with a valid token that carries the scope', async () => {
    const result = await withToken(signRs256(keys, claims()));
    assert.ok(result.ok);
    assert.equal(result.value.value.length, 5);
  });

  test('200 when aud is an array that contains this API', async () => {
    const result = await withToken(signRs256(keys, claims({ aud: ['api://other', AUDIENCE] })));
    assert.equal(result.ok, true);
  });

  test('401 without a token: a challenge with no error code', async () => {
    const result = await call(fetchTransport());
    assert.deepEqual(result, { ok: false, error: { kind: 'unauthorized', status: 401, challenge: 'Bearer realm="demo-api"' } });
  });

  test('401 for an expired token', () => expectInvalidToken(signRs256(keys, claims({ exp: Math.floor(Date.now() / 1000) - 3600 }))));

  test('401 for a token that is not valid yet', () =>
    expectInvalidToken(signRs256(keys, claims({ nbf: Math.floor(Date.now() / 1000) + 3600 }))));

  test('401 for a token issued to another audience', () => expectInvalidToken(signRs256(keys, claims({ aud: 'api://other' }))));

  test('401 for a token from another issuer', () =>
    expectInvalidToken(signRs256(keys, claims({ iss: 'https://other.example.org/' }))));

  test('401 for a token signed by a different key under the same key ID', () =>
    expectInvalidToken(signRs256(createKeys('k1'), claims())));

  test('401 for a token whose key ID is unknown', () => expectInvalidToken(signRs256(createKeys('k2'), claims())));

  test('401 for HS256 keyed with the public key (algorithm confusion)', () =>
    expectInvalidToken(signHs256WithPublicKey(keys, claims())));

  test('401 for a value that is not a JWT', () => expectInvalidToken('not-a-token'));

  test('403 for a valid token without the scope, with insufficient_scope and problem details', async () => {
    const result = await withToken(signRs256(keys, claims({ scp: 'Items.Write' })));
    assert.ok(!result.ok && result.error.kind === 'forbidden');
    assert.match(result.error.challenge || '', /error="insufficient_scope"/);
    assert.match(result.error.challenge || '', /scope="Items.Read"/);
    assert.equal(result.error.problem?.type, 'https://example.org/problems/insufficient-scope');
  });

  test('401 and 403 are not retried', async () => {
    const before401 = api.stats.byPath['/api/protected/items'] || 0;
    await call(fetchTransport());
    await withToken(signRs256(keys, claims({ scp: '' })));
    assert.equal(api.stats.byPath['/api/protected/items'] - before401, 2);
  });
});
