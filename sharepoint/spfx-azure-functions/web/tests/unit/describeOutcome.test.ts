import { test } from 'node:test';
import assert from 'node:assert/strict';

import { describeOutcome } from '../../src/services/describeOutcome';
import { OrdersOutcome } from '../../src/services/orders';

type Failure = Exclude<OrdersOutcome, { kind: 'ok' }>;

const EVERY_FAILURE: Failure[] = [
  { kind: 'unauthenticated' },
  { kind: 'unauthenticated', error: 'invalid_token' },
  { kind: 'insufficientScope', scope: 'Orders.Read' },
  { kind: 'insufficientScope' },
  { kind: 'forbidden' },
  { kind: 'noResponse', message: 'Failed to fetch' },
  { kind: 'timeout', timeoutMs: 10000 },
  { kind: 'cancelled' },
  { kind: 'unexpectedStatus', status: 404 },
  { kind: 'unexpectedStatus', status: 503 },
  { kind: 'invalidResponse', detail: 'Expected JSON, received "text/html".' }
];

test('every failure has a sentence for the reader', () => {
  for (const failure of EVERY_FAILURE) {
    assert.ok(describeOutcome(failure).title.length > 0, JSON.stringify(failure));
  }
});

// #region describe-tests
test('a refused token points at the token version and the registration', () => {
  const described = describeOutcome({ kind: 'unauthenticated', error: 'invalid_token' });
  assert.match(described.forAdministrator!, /requestedAccessTokenVersion 2/);
  assert.equal(described.canRetry, false);
});

test('a missing scope names it and points at the API access page', () => {
  const described = describeOutcome({ kind: 'insufficientScope', scope: 'Orders.Read' });
  assert.match(described.forAdministrator!, /Orders\.Read scope/);
  assert.match(described.forAdministrator!, /API access page/);
  assert.equal(described.canRetry, false);
});

test('no response names the three causes, CORS among them, and keeps the browser message', () => {
  const described = describeOutcome({ kind: 'noResponse', message: 'Failed to fetch' });
  assert.match(described.forAdministrator!, /not approved/);
  assert.match(described.forAdministrator!, /network failed/);
  assert.match(described.forAdministrator!, /CORS/);
  assert.match(described.forAdministrator!, /Failed to fetch$/);
  assert.equal(described.canRetry, true);
});
// #endregion

test('a missing scope without a name still reads as a sentence', () => {
  assert.match(describeOutcome({ kind: 'insufficientScope' }).forAdministrator!, /the required scope/);
});

test('a 404 points at the base URL, and only a server failure offers a retry', () => {
  const notFound = describeOutcome({ kind: 'unexpectedStatus', status: 404 });
  assert.match(notFound.forAdministrator!, /\/api\/orders/);
  assert.equal(notFound.canRetry, false);
  const unavailable = describeOutcome({ kind: 'unexpectedStatus', status: 503 });
  assert.equal(unavailable.canRetry, true);
  assert.match(unavailable.forAdministrator!, /EntraApi__TenantId/);
  assert.equal(describeOutcome({ kind: 'unexpectedStatus', status: 429 }).canRetry, true);
});

test('a timeout says how long the web part waited', () => {
  assert.equal(describeOutcome({ kind: 'timeout', timeoutMs: 10000 }).title,
    'The API did not answer within 10 seconds.');
});
