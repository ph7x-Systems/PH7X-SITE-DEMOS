// Integration tests, real HTTP: the CORS headers a browser would act on, read with node:http because
// a browser is the only client that enforces them. The server answers every origin; CORS only decides
// what the browser lets the page read.

import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { request } from 'node:http';
import { IncomingHttpHeaders } from 'node:http';
import { createKeys, AUDIENCE, ISSUER, SCOPE } from '../support/tokens';
import { RunningApi, startDemoApi } from '../support/demoApi';

const SHAREPOINT = 'https://contoso.sharepoint.com';

function raw(url: string, method: string, headers: Record<string, string>): Promise<{ status: number; headers: IncomingHttpHeaders }> {
  return new Promise((resolve, reject) => {
    const req = request(url, { method, headers }, (res) => {
      res.resume();
      res.on('end', () => resolve({ status: res.statusCode || 0, headers: res.headers }));
    });
    req.on('error', reject);
    req.end();
  });
}

describe('CORS for one origin', () => {
  let api: RunningApi;

  before(async () => {
    api = await startDemoApi({
      allowedOrigin: SHAREPOINT, jwks: createKeys('k1').jwks, issuer: ISSUER, audience: AUDIENCE, requiredScope: SCOPE
    });
  });
  after(async () => { await api.close(); });

  test('preflight from the SharePoint origin: 204, with the method and the Authorization header allowed', async () => {
    const res = await raw(`${api.url}/api/protected/items`, 'OPTIONS', {
      Origin: SHAREPOINT, 'Access-Control-Request-Method': 'GET', 'Access-Control-Request-Headers': 'authorization'
    });
    assert.equal(res.status, 204);
    assert.equal(res.headers['access-control-allow-origin'], SHAREPOINT);
    assert.equal(res.headers['access-control-allow-methods'], 'GET');
    assert.match(String(res.headers['access-control-allow-headers']), /Authorization/);
    assert.equal(res.headers['access-control-max-age'], '600');
  });

  test('preflight from another origin: refused, with no Access-Control-Allow-Origin', async () => {
    const res = await raw(`${api.url}/api/protected/items`, 'OPTIONS', {
      Origin: 'https://other.example.org', 'Access-Control-Request-Method': 'GET'
    });
    assert.equal(res.status, 403);
    assert.equal(res.headers['access-control-allow-origin'], undefined);
  });

  test('a response to the SharePoint origin names it, varies on Origin and exposes Retry-After', async () => {
    const res = await raw(`${api.url}/api/items`, 'GET', { Origin: SHAREPOINT });
    assert.equal(res.status, 200);
    assert.equal(res.headers['access-control-allow-origin'], SHAREPOINT);
    assert.equal(res.headers.vary, 'Origin');
    assert.match(String(res.headers['access-control-expose-headers']), /Retry-After/);
  });

  test('error responses carry the CORS headers too, so the page can read a 401 challenge or a 429', async () => {
    const unauthorized = await raw(`${api.url}/api/protected/items`, 'GET', { Origin: SHAREPOINT });
    assert.equal(unauthorized.status, 401);
    assert.equal(unauthorized.headers['access-control-allow-origin'], SHAREPOINT);
    assert.match(String(unauthorized.headers['access-control-expose-headers']), /WWW-Authenticate/);
    const limited = await raw(`${api.url}/api/status/429?retryAfter=5`, 'GET', { Origin: SHAREPOINT });
    assert.equal(limited.headers['access-control-allow-origin'], SHAREPOINT);
    assert.equal(limited.headers['retry-after'], '5');
  });

  test('another origin still gets an answer, without the header that lets a browser page read it', async () => {
    const res = await raw(`${api.url}/api/items`, 'GET', { Origin: 'https://other.example.org' });
    assert.equal(res.status, 200);
    assert.equal(res.headers['access-control-allow-origin'], undefined);
  });
});
