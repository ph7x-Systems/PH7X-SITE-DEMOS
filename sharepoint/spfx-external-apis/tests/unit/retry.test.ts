// Unit tests: Retry-After parsing, which requests may be repeated, and how long to wait.

import { describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { isRetryable, nextDelay, parseRetryAfter, RetryPolicy } from '../../src/services/retry';

const NOW = Date.UTC(2026, 11, 10, 12, 0, 0);
const POLICY: RetryPolicy = { maxAttempts: 3, baseDelayMs: 500, maxDelayMs: 8000 };

describe('parseRetryAfter (RFC 9110, 10.2.3)', () => {
  test('reads delay-seconds', () => {
    assert.equal(parseRetryAfter('120', NOW), 120000);
    assert.equal(parseRetryAfter(' 0 ', NOW), 0);
  });

  test('reads an HTTP-date relative to now, and never returns a negative delay', () => {
    assert.equal(parseRetryAfter('Thu, 10 Dec 2026 12:00:30 GMT', NOW), 30000);
    assert.equal(parseRetryAfter('Thu, 10 Dec 2026 11:59:00 GMT', NOW), 0);
  });

  test('returns undefined for an absent or unreadable header', () => {
    assert.equal(parseRetryAfter(null, NOW), undefined);
    assert.equal(parseRetryAfter('soon', NOW), undefined);
    assert.equal(parseRetryAfter('-5', NOW), undefined);
  });
});

describe('isRetryable', () => {
  test('retries throttling, network failures and transient 5xx for idempotent methods', () => {
    assert.equal(isRetryable('GET', { kind: 'rateLimited', status: 429 }), true);
    assert.equal(isRetryable('GET', { kind: 'network', message: 'Failed to fetch' }), true);
    assert.equal(isRetryable('PUT', { kind: 'server', status: 503 }), true);
    assert.equal(isRetryable('DELETE', { kind: 'server', status: 504 }), true);
  });

  test('never retries POST or PATCH, whatever the failure', () => {
    assert.equal(isRetryable('POST', { kind: 'server', status: 503 }), false);
    assert.equal(isRetryable('PATCH', { kind: 'rateLimited', status: 429 }), false);
  });

  test('does not retry 500, client errors, timeouts, cancellation or invalid bodies', () => {
    assert.equal(isRetryable('GET', { kind: 'server', status: 500 }), false);
    assert.equal(isRetryable('GET', { kind: 'unauthorized', status: 401 }), false);
    assert.equal(isRetryable('GET', { kind: 'timeout', timeoutMs: 1000 }), false);
    assert.equal(isRetryable('GET', { kind: 'cancelled' }), false);
    assert.equal(isRetryable('GET', { kind: 'invalidResponse', reason: 'notJson', detail: '' }), false);
  });
});

describe('nextDelay', () => {
  test('waits at least what Retry-After asks, with at most 10% jitter', () => {
    assert.equal(nextDelay(1, 2000, POLICY, () => 0), 2000);
    assert.equal(nextDelay(1, 2000, POLICY, () => 0.999), 2199);
  });

  test('never waits past the cap because of jitter', () => {
    assert.equal(nextDelay(1, 8000, POLICY, () => 0.999), 8000);
  });

  test('does not wait for a Retry-After longer than the cap', () => {
    assert.equal(nextDelay(1, 9000, POLICY, () => 0), undefined);
  });

  test('uses full jitter on an exponential step without Retry-After', () => {
    assert.equal(nextDelay(1, undefined, POLICY, () => 0.5), 250);
    assert.equal(nextDelay(2, undefined, POLICY, () => 0.5), 500);
    assert.equal(nextDelay(2, undefined, { ...POLICY, maxAttempts: 9 }, () => 0.999), 999);
    assert.equal(nextDelay(8, undefined, { ...POLICY, maxAttempts: 9 }, () => 0.999), 7992);
  });

  test('stops after the last attempt', () => {
    assert.equal(nextDelay(3, undefined, POLICY, () => 0), undefined);
    assert.equal(nextDelay(1, 100, { ...POLICY, maxAttempts: 1 }, () => 0), undefined);
  });
});
