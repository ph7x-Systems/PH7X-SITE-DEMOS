// Unit tests, simulated responses: problem details and the mapping of statuses to errors.

import { describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { errorFromStatus, readProblem } from '../../src/services/errors';
import { response } from '../support/fakes';

describe('readProblem (RFC 9457)', () => {
  test('reads the five standard members and keeps the others as extensions', () => {
    const problem = readProblem('application/problem+json', JSON.stringify({
      type: 'https://example.org/problems/validation', title: 'Invalid', status: 400, detail: 'pageSize',
      instance: '/api/items', errors: { pageSize: ['too big'] }
    }));
    assert.deepEqual(problem, {
      type: 'https://example.org/problems/validation', title: 'Invalid', status: 400, detail: 'pageSize',
      instance: '/api/items', extensions: { errors: { pageSize: ['too big'] } }
    });
  });

  test('defaults type to about:blank, as the RFC does', () => {
    assert.equal(readProblem('application/problem+json; charset=utf-8', '{"title":"Oops"}')?.type, 'about:blank');
  });

  test('ignores a body that is not application/problem+json', () => {
    assert.equal(readProblem('application/json', '{"title":"Oops"}'), undefined);
    assert.equal(readProblem(null, '{"title":"Oops"}'), undefined);
  });

  test('refuses members of the wrong type and bodies that are not JSON objects', () => {
    assert.equal(readProblem('application/problem+json', '{"status":"400"}'), undefined);
    assert.equal(readProblem('application/problem+json', '{"title":42}'), undefined);
    assert.equal(readProblem('application/problem+json', '[1,2]'), undefined);
    assert.equal(readProblem('application/problem+json', 'not json'), undefined);
  });
});

describe('errorFromStatus', () => {
  const plain = response(0).headers;

  test('maps each status the web part distinguishes', () => {
    assert.equal(errorFromStatus(400, plain, '', undefined).kind, 'badRequest');
    assert.equal(errorFromStatus(401, plain, '', undefined).kind, 'unauthorized');
    assert.equal(errorFromStatus(403, plain, '', undefined).kind, 'forbidden');
    assert.equal(errorFromStatus(404, plain, '', undefined).kind, 'notFound');
    assert.equal(errorFromStatus(429, plain, '', 2000).kind, 'rateLimited');
    assert.equal(errorFromStatus(500, plain, '', undefined).kind, 'server');
    assert.equal(errorFromStatus(503, plain, '', undefined).kind, 'server');
    assert.equal(errorFromStatus(409, plain, '', undefined).kind, 'unexpectedStatus');
  });

  test('keeps the WWW-Authenticate challenge on 401 and 403', () => {
    const headers = response(401, '', { 'WWW-Authenticate': 'Bearer error="invalid_token"' }).headers;
    assert.deepEqual(errorFromStatus(401, headers, '', undefined),
      { kind: 'unauthorized', status: 401, challenge: 'Bearer error="invalid_token"' });
  });

  test('carries the Retry-After delay on 429 and the problem on 5xx', () => {
    assert.deepEqual(errorFromStatus(429, plain, '', 3000), { kind: 'rateLimited', status: 429, retryAfterMs: 3000 });
    const headers = response(500, '', { 'Content-Type': 'application/problem+json' }).headers;
    const error = errorFromStatus(500, headers, '{"title":"Broken"}', undefined);
    assert.equal(error.kind === 'server' && error.problem?.title, 'Broken');
  });
});
