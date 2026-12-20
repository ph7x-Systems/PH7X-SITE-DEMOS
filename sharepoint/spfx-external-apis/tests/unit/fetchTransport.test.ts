// Unit tests, simulated fetch: what the fetch adapter hands to the platform.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fetchTransport } from '../../src/adapters/fetchTransport';

test('fetchTransport forwards method, headers and signal, and never sends cookies', async () => {
  let seen: { url: string; init: RequestInit } | undefined;
  const transport = fetchTransport(async (url, init) => {
    seen = { url, init };
    return new Response('{}', { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
  const controller = new AbortController();
  const response = await transport({
    method: 'GET', url: 'https://api.example.org/api/items', headers: { Accept: 'application/json' }, signal: controller.signal
  });
  assert.equal(response.status, 200);
  assert.equal(seen?.url, 'https://api.example.org/api/items');
  assert.equal(seen?.init.method, 'GET');
  assert.equal(seen?.init.signal, controller.signal);
  assert.equal(seen?.init.credentials, 'omit');
  assert.deepEqual(seen?.init.headers, { Accept: 'application/json' });
});
