import { test } from 'node:test';
import assert from 'node:assert/strict';

import { OrdersClient, OrdersOutcome } from '../../src/services/orders';
import { HttpTransport } from '../../src/services/http';
import { answering, deaf, json, listening, ORDERS, problem, response, stalledBody } from '../support/fakes';

const BASE = 'https://contoso-orders.azurewebsites.net';

function client(transport: HttpTransport, timeoutMs = 1000, base = BASE): OrdersClient {
  return new OrdersClient(transport, base, { timeoutMs });
}

async function outcomeOf(step: Parameters<typeof answering>[0]): Promise<OrdersOutcome> {
  return client(answering(step).transport).listMyOrders();
}

test('a 200 with the orders returns them', async () => {
  assert.deepEqual(await outcomeOf(json(200, ORDERS)), { kind: 'ok', orders: ORDERS.value });
});

test('an empty list is a success, not a failure', async () => {
  assert.deepEqual(await outcomeOf(json(200, { value: [] })), { kind: 'ok', orders: [] });
});

test('the request is a GET of /api/orders that asks for JSON', async () => {
  const { transport, calls } = answering(json(200, ORDERS));
  await client(transport).listMyOrders();
  assert.equal(calls.length, 1);
  assert.equal(calls[0].method, 'GET');
  assert.equal(calls[0].url, `${BASE}/api/orders`);
  assert.deepEqual(calls[0].headers, { Accept: 'application/json' });
  assert.equal(calls[0].body, undefined);
});

test('a base URL with a path and trailing slashes keeps its path', async () => {
  const { transport, calls } = answering(json(200, ORDERS));
  await client(transport, 1000, 'https://api.contoso.com/orders//').listMyOrders();
  assert.equal(calls[0].url, 'https://api.contoso.com/orders/api/orders');
});

// #region refusal-tests
test('a 401 without an error code means no token reached the code', async () => {
  assert.deepEqual(await outcomeOf(problem(401, { title: 'Unauthorized' })),
    { kind: 'unauthenticated', error: undefined });
});

test('a 401 invalid_token is read from the body, where a cross-origin script can see it', async () => {
  assert.deepEqual(await outcomeOf(problem(401, { error: 'invalid_token' })),
    { kind: 'unauthenticated', error: 'invalid_token' });
});

test('a 401 from App Service authentication, with no problem body, is still unauthenticated', async () => {
  assert.deepEqual(await outcomeOf(response(401, '', { 'Content-Type': 'text/html' })),
    { kind: 'unauthenticated', error: undefined });
});

test('a 403 insufficient_scope names the scope the Function requires', async () => {
  assert.deepEqual(await outcomeOf(problem(403, { error: 'insufficient_scope', scope: 'Orders.Read' })),
    { kind: 'insufficientScope', scope: 'Orders.Read' });
});

test('a 403 without insufficient_scope is a refusal in front of the code', async () => {
  assert.deepEqual(await outcomeOf(response(403, 'You do not have permission.', { 'Content-Type': 'text/plain' })),
    { kind: 'forbidden' });
  assert.deepEqual(await outcomeOf(problem(403, { error: 'access_denied' })), { kind: 'forbidden' });
});
// #endregion

test('the error code is read only from an RFC 9457 body', async () => {
  const plain = response(401, JSON.stringify({ error: 'invalid_token' }), { 'Content-Type': 'application/json' });
  assert.deepEqual(await outcomeOf(plain), { kind: 'unauthenticated', error: undefined });
  const broken = response(401, '{not json', { 'Content-Type': 'application/problem+json' });
  assert.deepEqual(await outcomeOf(broken), { kind: 'unauthenticated', error: undefined });
});

test('members of the wrong type are ignored', async () => {
  assert.deepEqual(await outcomeOf(problem(403, { error: 'insufficient_scope', scope: ['Orders.Read'] })),
    { kind: 'insufficientScope', scope: undefined });
  assert.deepEqual(await outcomeOf(problem(401, { error: 42 })), { kind: 'unauthenticated', error: undefined });
});

test('other statuses are reported with their status', async () => {
  assert.deepEqual(await outcomeOf(response(404)), { kind: 'unexpectedStatus', status: 404 });
  assert.deepEqual(await outcomeOf(problem(500)), { kind: 'unexpectedStatus', status: 500 });
  assert.deepEqual(await outcomeOf(response(204)), { kind: 'unexpectedStatus', status: 204 });
});

// #region invalid-response-tests
test('a sign-in page answered with a 200 is not data', async () => {
  const outcome = await outcomeOf(response(200, '<html>Sign in</html>', { 'Content-Type': 'text/html; charset=utf-8' }));
  assert.deepEqual(outcome, { kind: 'invalidResponse', detail: 'Expected JSON, received "text/html".' });
});

test('a 200 without a content type is not data', async () => {
  const outcome = await outcomeOf(response(200, JSON.stringify(ORDERS)));
  assert.equal(outcome.kind, 'invalidResponse');
});

test('a body that is not JSON is reported as such', async () => {
  const outcome = await outcomeOf(response(200, '{"value": [', { 'Content-Type': 'application/json' }));
  assert.deepEqual(outcome, { kind: 'invalidResponse', detail: 'The response body is not valid JSON.' });
});

test('JSON of another shape is refused', async () => {
  for (const body of [[], { orders: [] }, { value: {} }, null, 'text']) {
    assert.equal((await outcomeOf(json(200, body))).kind, 'invalidResponse', JSON.stringify(body));
  }
});

test('an order with a field of the wrong type refuses the whole list', async () => {
  const good = ORDERS.value[0];
  const wrong = [
    { ...good, total: '129.50' },
    { ...good, total: null },
    { ...good, id: 7 },
    { ...good, currency: 'euro' },
    { ...good, placed: '12/12/2026' },
    { ...good, placed: '2026-12-12T10:00:00Z' },
    { id: good.id, title: good.title }
  ];
  for (const order of wrong) {
    assert.equal((await outcomeOf(json(200, { value: [ORDERS.value[1], order] }))).kind, 'invalidResponse',
      JSON.stringify(order));
  }
});
// #endregion

// #region no-response-tests
test('a transport that throws, as a CORS refusal or a failed token request does, is noResponse', async () => {
  assert.deepEqual(await outcomeOf(new TypeError('Failed to fetch')),
    { kind: 'noResponse', message: 'Failed to fetch' });
});

test('the client times out a transport that ignores its signal', async () => {
  assert.deepEqual(await client(deaf, 20).listMyOrders(), { kind: 'timeout', timeoutMs: 20 });
});

test('the client times out a body that never finishes', async () => {
  assert.deepEqual(await client(stalledBody, 20).listMyOrders(), { kind: 'timeout', timeoutMs: 20 });
});

test('the timeout aborts the signal the transport received', async () => {
  let received: AbortSignal | undefined;
  const transport: HttpTransport = (request) => { received = request.signal; return listening(request); };
  await client(transport, 20).listMyOrders();
  assert.equal(received?.aborted, true);
});

test('the caller cancelling ends the call as cancelled, not as a timeout', async () => {
  const caller = new AbortController();
  const pending = client(listening, 1000).listMyOrders(caller.signal);
  caller.abort();
  assert.deepEqual(await pending, { kind: 'cancelled' });
});

test('a signal already aborted sends nothing', async () => {
  const { transport, calls } = answering(json(200, ORDERS));
  const caller = new AbortController();
  caller.abort();
  assert.deepEqual(await client(transport).listMyOrders(caller.signal), { kind: 'cancelled' });
  assert.equal(calls.length, 0);
});

// #endregion
