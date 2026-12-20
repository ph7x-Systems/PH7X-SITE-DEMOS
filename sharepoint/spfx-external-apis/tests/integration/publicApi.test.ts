// Integration tests, real HTTP: the service layer against the demonstration API on 127.0.0.1.
// Nothing is simulated below the transport: requests leave through fetch and the server answers them.

import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { fetchTransport } from '../../src/adapters/fetchTransport';
import { ApiClient, ApiEvent } from '../../src/services/apiClient';
import { createItemsReader, demoApiSource, DisplayItem } from '../../src/services/items';
import { isItemPage } from '../../src/services/validation';
import { createKeys, AUDIENCE, ISSUER, SCOPE } from '../support/tokens';
import { eventually, RunningApi, startDemoApi } from '../support/demoApi';

const FAST_RETRY = { maxAttempts: 3, baseDelayMs: 20, maxDelayMs: 2000 };

describe('public API over HTTP', () => {
  let api: RunningApi;
  const client = (timeoutMs = 2000, onEvent?: (e: ApiEvent) => void): ApiClient =>
    new ApiClient(fetchTransport(), { timeoutMs, retry: FAST_RETRY, onEvent });

  before(async () => {
    api = await startDemoApi({
      allowedOrigin: 'https://contoso.sharepoint.com', jwks: createKeys('k1').jwks,
      issuer: ISSUER, audience: AUDIENCE, requiredScope: SCOPE
    });
  });
  after(async () => { await api.close(); });

  test('200: reads the first page and an absolute next link on the same origin', async () => {
    const result = await client().getJson(`${api.url}/api/items?pageSize=5`, isItemPage);
    assert.ok(result.ok);
    assert.equal(result.value.value.length, 5);
    assert.equal(result.value.nextLink, `${api.url}/api/items?pageSize=5&page=2`);
  });

  test('pagination: follows next links to the end, twelve items in three pages', async () => {
    const reader = createItemsReader(client(), demoApiSource(api.url, '/api/items', 5));
    const items: DisplayItem[] = [];
    let pages = 0;
    let page = await reader.firstPage();
    for (;;) {
      assert.ok(page.ok);
      pages++;
      items.push(...page.value.items);
      if (!page.value.nextLink) {
        break;
      }
      page = await reader.nextPage(page.value.nextLink);
    }
    assert.equal(pages, 3);
    assert.deepEqual(items.map((i) => i.id), ['1', '2', '3', '4', '5', '6', '7', '8', '9', '10', '11', '12']);
  });

  test('400: returns the problem details, extension members included', async () => {
    const result = await client().getJson(`${api.url}/api/items?pageSize=0`, isItemPage);
    assert.ok(!result.ok && result.error.kind === 'badRequest');
    assert.equal(result.error.problem?.type, 'https://example.org/problems/validation');
    assert.deepEqual(result.error.problem?.extensions, { errors: { pageSize: ['Must be from 1 to 50.'] } });
  });

  test('404: maps to notFound with the problem type', async () => {
    const result = await client().getJson(`${api.url}/api/nothing-here`, isItemPage);
    assert.ok(!result.ok && result.error.kind === 'notFound');
    assert.equal(result.error.problem?.type, 'https://example.org/problems/not-found');
  });

  test('500: reported at once, not retried', async () => {
    const result = await client().getJson(`${api.url}/api/status/500`, isItemPage);
    assert.equal(!result.ok && result.error.kind, 'server');
    assert.equal(api.stats.byPath['/api/status/500'], 1);
  });

  test('503: retried, and the third attempt succeeds', async () => {
    const result = await client().getJson(`${api.url}/api/flaky?key=a&failures=2&status=503`, isItemPage);
    assert.equal(result.ok, true);
    assert.equal(api.stats.byPath['/api/flaky'], 3);
  });

  test('503 every time: gives up after three attempts', async () => {
    const result = await client().getJson(`${api.url}/api/status/503`, isItemPage);
    assert.ok(!result.ok && result.error.kind === 'server');
    assert.equal(result.error.status, 503);
    assert.equal(api.stats.byPath['/api/status/503'], 3);
  });

  test('429 with Retry-After: 1 waits about a second, then succeeds', async () => {
    const events: ApiEvent[] = [];
    const started = Date.now();
    const result = await client(2000, (e) => events.push(e))
      .getJson(`${api.url}/api/flaky?key=b&failures=1&status=429&retryAfter=1`, isItemPage);
    assert.equal(result.ok, true);
    const retry = events.find((e) => e.type === 'retry');
    assert.ok(retry && retry.type === 'retry' && retry.delayMs >= 1000 && retry.delayMs <= 1100);
    assert.ok(Date.now() - started >= 1000);
  });

  test('429 with a Retry-After beyond the cap: reported, not waited for', async () => {
    const result = await client().getJson(`${api.url}/api/status/429?retryAfter=120`, isItemPage);
    assert.deepEqual(result, { ok: false, error: { kind: 'rateLimited', status: 429, retryAfterMs: 120000 } });
    assert.equal(api.stats.byPath['/api/status/429'], 1);
  });

  test('timeout: a slow answer is abandoned and the connection is closed', async () => {
    const abortedBefore = api.stats.aborted;
    const result = await client(200).getJson(`${api.url}/api/slow?delayMs=5000`, isItemPage);
    assert.deepEqual(result, { ok: false, error: { kind: 'timeout', timeoutMs: 200 } });
    assert.ok(await eventually(() => api.stats.aborted > abortedBefore), 'the server saw the request go away');
  });

  test('cancellation: the caller aborts, and the server sees the request go away', async () => {
    const abortedBefore = api.stats.aborted;
    const controller = new AbortController();
    setTimeout(() => controller.abort(), 100);
    const result = await client(5000).getJson(`${api.url}/api/slow?delayMs=5000`, isItemPage, { signal: controller.signal });
    assert.deepEqual(result, { ok: false, error: { kind: 'cancelled' } });
    assert.ok(await eventually(() => api.stats.aborted > abortedBefore));
  });

  test('invalid JSON with a JSON content type: notJson', async () => {
    const result = await client().getJson(`${api.url}/api/invalid-json`, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'notJson');
  });

  test('valid JSON of the wrong shape: wrongShape', async () => {
    const result = await client().getJson(`${api.url}/api/wrong-shape`, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'wrongShape');
  });

  test('an HTML sign-in page with status 200: wrongContentType', async () => {
    const result = await client().getJson(`${api.url}/api/sign-in-page`, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'wrongContentType');
  });

  test('a next link to another origin: refused before it is followed', async () => {
    const reader = createItemsReader(client(), demoApiSource(api.url, '/api/foreign-next-link', 2));
    const result = await reader.firstPage();
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'untrustedLink');
  });
});
