// Unit tests, no transport at all: the property pane checks and the user-facing error messages.

import { describe, test } from 'node:test';
import assert from 'node:assert/strict';
import {
  DEFAULT_SETTINGS, settingsProblems, validateApiBaseUrl, validateApiResource, validateWholeNumber
} from '../../src/services/settings';
import { describeError } from '../../src/services/describeError';
import { ApiError } from '../../src/services/errors';
import { isApiItem, isItemPage } from '../../src/services/validation';

describe('validateApiBaseUrl', () => {
  test('accepts https, and plain http only for localhost', () => {
    assert.equal(validateApiBaseUrl('https://api.example.org'), '');
    assert.equal(validateApiBaseUrl('http://localhost:7071'), '');
    assert.equal(validateApiBaseUrl('http://127.0.0.1:7071'), '');
    assert.match(validateApiBaseUrl('http://api.example.org'), /https/);
  });

  test('refuses a query string, which is where API keys tend to travel', () => {
    assert.match(validateApiBaseUrl('https://api.example.org/?code=abc'), /readable by everyone/);
    assert.match(validateApiBaseUrl('https://api.example.org/?subscription-key=abc'), /readable by everyone/);
  });

  test('refuses credentials in the URL and values that are not URLs', () => {
    assert.match(validateApiBaseUrl('https://user:pass@api.example.org'), /user name and password/);
    assert.match(validateApiBaseUrl('api.example.org'), /absolute URL/);
  });
});

describe('validateApiResource and validateWholeNumber', () => {
  test('accepts an Application ID URI, a client ID or an https identifier', () => {
    assert.equal(validateApiResource('api://00000000-0000-0000-0000-000000000000'), '');
    assert.equal(validateApiResource('00000000-0000-0000-0000-000000000000'), '');
    assert.equal(validateApiResource('https://api.example.org'), '');
    assert.notEqual(validateApiResource('Contoso API'), '');
  });

  test('accepts whole numbers in range only', () => {
    assert.equal(validateWholeNumber(5, 1, 50), '');
    assert.equal(validateWholeNumber('50', 1, 50), '');
    assert.notEqual(validateWholeNumber(0, 1, 50), '');
    assert.notEqual(validateWholeNumber('2.5', 1, 50), '');
    assert.notEqual(validateWholeNumber('', 1, 50), '');
  });
});

describe('settingsProblems', () => {
  test('finds nothing wrong with the defaults', () => {
    assert.deepEqual(settingsProblems(DEFAULT_SETTINGS), []);
  });

  test('checks the API resource only for the Entra source', () => {
    const bad = { ...DEFAULT_SETTINGS, apiResource: 'not a resource' };
    assert.deepEqual(settingsProblems(bad), []);
    assert.equal(settingsProblems({ ...bad, source: 'entra' }).length, 1);
  });

  test('ignores the base URL for Graph and SharePoint, which have fixed endpoints', () => {
    assert.deepEqual(settingsProblems({ ...DEFAULT_SETTINGS, source: 'graph', apiBaseUrl: 'nonsense' }), []);
    assert.deepEqual(settingsProblems({ ...DEFAULT_SETTINGS, source: 'sharepoint', apiBaseUrl: 'nonsense' }), []);
  });
});

describe('describeError', () => {
  const every: ApiError[] = [
    { kind: 'badRequest', status: 400, problem: { type: 'about:blank', title: 'Invalid', detail: 'pageSize', extensions: {} } },
    { kind: 'unauthorized', status: 401 },
    { kind: 'forbidden', status: 403 },
    { kind: 'notFound', status: 404 },
    { kind: 'rateLimited', status: 429, retryAfterMs: 1500 },
    { kind: 'server', status: 503 },
    { kind: 'unexpectedStatus', status: 409 },
    { kind: 'timeout', timeoutMs: 10000 },
    { kind: 'cancelled' },
    { kind: 'network', message: 'Failed to fetch' },
    { kind: 'invalidResponse', reason: 'wrongShape', detail: 'Bad shape.' }
  ];

  test('has a sentence for every kind of error', () => {
    every.forEach((error) => assert.ok(describeError(error).title.length > 0, error.kind));
  });

  test('offers Try again only where asking again can help', () => {
    const retryable = every.filter((e) => describeError(e).canRetry).map((e) => e.kind);
    assert.deepEqual(retryable, ['unauthorized', 'rateLimited', 'server', 'timeout', 'cancelled', 'network']);
  });

  test('uses the problem details and the Retry-After the API sent', () => {
    assert.equal(describeError(every[0]).detail, 'Invalid pageSize');
    assert.equal(describeError(every[4]).detail, 'Try again in 2 seconds.');
    assert.equal(describeError(every[7]).title, 'The API did not answer within 10 seconds.');
  });
});

describe('item guards', () => {
  test('accept a well-formed page and refuse a page with a broken item', () => {
    const good = { id: '1', title: 'One', updated: '2026-12-01T09:00:00.000Z' };
    assert.ok(isItemPage({ value: [good], nextLink: null }));
    assert.equal(isItemPage({ value: [good, { ...good, id: '' }] }), false);
    assert.equal(isItemPage({ value: [good], nextLink: 42 }), false);
    assert.equal(isApiItem({ ...good, updated: '2026-13-45T99:00:00Z' }), false);
  });
});
