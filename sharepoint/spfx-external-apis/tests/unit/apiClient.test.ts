// Unit tests, simulated transports: timeout, cancellation, retries and response validation in ApiClient.

import { describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { ApiClient, ApiEvent, ApiClientOptions } from '../../src/services/apiClient';
import { HttpTransport } from '../../src/services/http';
import { isItemPage } from '../../src/services/validation';
import { deaf, json, listening, problemJson, recordingSleep, response, scripted } from '../support/fakes';

const PAGE = { value: [{ id: '1', title: 'One', updated: '2026-12-01T09:00:00.000Z' }] };
const URL_ = 'https://api.example.org/api/items?pageSize=5';

function client(transport: HttpTransport, options: Partial<ApiClientOptions> = {}): ApiClient {
  return new ApiClient(transport, { timeoutMs: 1000, random: () => 0, sleep: recordingSleep().sleep, ...options });
}

describe('ApiClient.getJson: what arrives', () => {
  test('returns the value when status, media type and shape are right', async () => {
    const { transport, calls } = scripted(json(200, PAGE));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.deepEqual(result, { ok: true, value: PAGE });
    assert.equal(calls[0].method, 'GET');
    assert.equal(calls[0].headers?.Accept, 'application/json');
  });

  test('refuses a 200 that is not JSON, such as a sign-in page', async () => {
    const { transport } = scripted(response(200, '<html>Sign in</html>', { 'Content-Type': 'text/html' }));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'wrongContentType');
  });

  test('refuses a body that does not parse', async () => {
    const { transport } = scripted(response(200, '{"value": [', { 'Content-Type': 'application/json' }));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'notJson');
  });

  test('refuses JSON of the wrong shape instead of passing it on as any', async () => {
    const { transport } = scripted(json(200, { items: 'not an array' }));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'wrongShape');
  });

  test('refuses an item whose date is not a date', async () => {
    const { transport } = scripted(json(200, { value: [{ id: '1', title: 'One', updated: 'yesterday' }] }));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'invalidResponse' && result.error.reason, 'wrongShape');
  });

  test('maps a 400 with problem details and does not retry it', async () => {
    const { transport, calls } = scripted(problemJson(400, { title: 'Invalid', detail: 'pageSize' }));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.equal(!result.ok && result.error.kind === 'badRequest' && result.error.problem?.detail, 'pageSize');
    assert.equal(calls.length, 1);
  });

  test('maps a transport rejection to a network error, which is how a browser reports a CORS refusal', async () => {
    const { transport } = scripted(new TypeError('Failed to fetch'));
    const result = await client(transport, { retry: { maxAttempts: 1, baseDelayMs: 0, maxDelayMs: 0 } })
      .getJson(URL_, isItemPage);
    assert.deepEqual(result, { ok: false, error: { kind: 'network', message: 'Failed to fetch' } });
  });
});

describe('ApiClient: timeout and cancellation', () => {
  test('times out a transport that honours the signal', async () => {
    const result = await client(listening, { timeoutMs: 30 }).getJson(URL_, isItemPage);
    assert.deepEqual(result, { ok: false, error: { kind: 'timeout', timeoutMs: 30 } });
  });

  test('times out even a transport that ignores the signal', async () => {
    const started = Date.now();
    const result = await client(deaf, { timeoutMs: 30 }).getJson(URL_, isItemPage);
    assert.deepEqual(result, { ok: false, error: { kind: 'timeout', timeoutMs: 30 } });
    assert.ok(Date.now() - started < 1000);
  });

  test('passes an AbortSignal to the transport and aborts it on timeout', async () => {
    let seen: AbortSignal | undefined;
    const spy: HttpTransport = (request) => { seen = request.signal; return listening(request); };
    await client(spy, { timeoutMs: 20 }).getJson(URL_, isItemPage);
    assert.equal(seen?.aborted, true);
  });

  test('returns cancelled when the caller aborts during the request', async () => {
    const controller = new AbortController();
    setTimeout(() => controller.abort(), 20);
    const result = await client(listening, { timeoutMs: 5000 }).getJson(URL_, isItemPage, { signal: controller.signal });
    assert.deepEqual(result, { ok: false, error: { kind: 'cancelled' } });
  });

  test('does not send at all when the caller has already cancelled', async () => {
    const { transport, calls } = scripted(json(200, PAGE));
    const controller = new AbortController();
    controller.abort();
    const result = await client(transport).getJson(URL_, isItemPage, { signal: controller.signal });
    assert.deepEqual(result, { ok: false, error: { kind: 'cancelled' } });
    assert.equal(calls.length, 0);
  });

  test('returns cancelled when the caller aborts while waiting to retry', async () => {
    const controller = new AbortController();
    const { transport, calls } = scripted(response(503));
    const sleep = async (_ms: number, signal?: AbortSignal): Promise<void> => {
      controller.abort();
      if (signal?.aborted) {
        throw new Error('cancelled');
      }
    };
    const result = await client(transport, { sleep }).getJson(URL_, isItemPage, { signal: controller.signal });
    assert.deepEqual(result, { ok: false, error: { kind: 'cancelled' } });
    assert.equal(calls.length, 1);
  });
});

describe('ApiClient: retries', () => {
  test('retries a 503 and returns the later success', async () => {
    const recorder = recordingSleep();
    const { transport, calls } = scripted(response(503), json(200, PAGE));
    const result = await client(transport, { sleep: recorder.sleep }).getJson(URL_, isItemPage);
    assert.equal(result.ok, true);
    assert.equal(calls.length, 2);
    assert.equal(recorder.delays.length, 1);
  });

  test('waits what Retry-After asks on a 429', async () => {
    const recorder = recordingSleep();
    const { transport } = scripted(response(429, '', { 'Retry-After': '2' }), json(200, PAGE));
    await client(transport, { sleep: recorder.sleep }).getJson(URL_, isItemPage);
    assert.deepEqual(recorder.delays, [2000]);
  });

  test('reports a 429 whose Retry-After exceeds the cap instead of waiting', async () => {
    const recorder = recordingSleep();
    const { transport, calls } = scripted(response(429, '', { 'Retry-After': '120' }));
    const result = await client(transport, { sleep: recorder.sleep }).getJson(URL_, isItemPage);
    assert.deepEqual(result, { ok: false, error: { kind: 'rateLimited', status: 429, retryAfterMs: 120000 } });
    assert.equal(calls.length, 1);
    assert.deepEqual(recorder.delays, []);
  });

  test('stops after maxAttempts and returns the last error', async () => {
    const { transport, calls } = scripted(response(503));
    const result = await client(transport).getJson(URL_, isItemPage);
    assert.equal(!result.ok && result.error.kind, 'server');
    assert.equal(calls.length, 3);
  });

  test('does not retry a 500', async () => {
    const { transport, calls } = scripted(response(500));
    await client(transport).getJson(URL_, isItemPage);
    assert.equal(calls.length, 1);
  });

  test('does not retry a POST, even on 503', async () => {
    const { transport, calls } = scripted(response(503));
    const result = await client(transport).send({ method: 'POST', url: URL_, body: '{}' });
    assert.equal(!result.ok && result.error.kind, 'server');
    assert.equal(calls.length, 1);
  });

  test('reports each response and retry without the query string', async () => {
    const events: ApiEvent[] = [];
    const { transport } = scripted(response(503), json(200, PAGE));
    await client(transport, { onEvent: (e) => events.push(e) }).getJson(URL_, isItemPage);
    assert.deepEqual(events.map((e) => e.type), ['response', 'retry', 'response']);
    assert.ok(events.every((e) => e.target === 'https://api.example.org/api/items'));
  });
});
