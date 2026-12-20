import { test } from 'node:test';
import assert from 'node:assert/strict';

import {
  DEFAULT_SETTINGS,
  settingsProblems,
  validateApiBaseUrl,
  validateApiResource,
  validateTimeout
} from '../../src/services/settings';

test('an https base URL is accepted, with or without a path', () => {
  assert.equal(validateApiBaseUrl('https://contoso-orders.azurewebsites.net'), '');
  assert.equal(validateApiBaseUrl('https://api.contoso.com/orders/'), '');
});

test('plain http is accepted only for the local Functions host', () => {
  assert.equal(validateApiBaseUrl('http://localhost:7071'), '');
  assert.equal(validateApiBaseUrl('http://127.0.0.1:7071'), '');
  assert.match(validateApiBaseUrl('http://contoso-orders.azurewebsites.net'), /Use https/);
});

// #region key-in-settings-test
test('a function key in the URL is refused, and the message says why', () => {
  const message = validateApiBaseUrl('https://contoso-orders.azurewebsites.net/?code=abc123');
  assert.match(message, /function key/);
  assert.match(message, /Everyone who can open the page can read it/);
});
// #endregion

test('any other query string, a fragment and credentials are refused', () => {
  assert.match(validateApiBaseUrl('https://contoso-orders.azurewebsites.net/?tenant=1'), /query string/);
  assert.match(validateApiBaseUrl('https://contoso-orders.azurewebsites.net/#orders'), /fragment/);
  assert.match(validateApiBaseUrl('https://user:secret@contoso-orders.azurewebsites.net'), /user name and password/);
});

test('a value that is not an absolute URL is refused', () => {
  assert.match(validateApiBaseUrl('contoso-orders.azurewebsites.net'), /absolute URL/);
  assert.match(validateApiBaseUrl(''), /absolute URL/);
});

test('the API resource is an Application ID URI or a client ID', () => {
  assert.equal(validateApiResource('api://6e1c3a52-0000-4000-8000-000000000002'), '');
  assert.equal(validateApiResource('6e1c3a52-0000-4000-8000-000000000002'), '');
  assert.equal(validateApiResource('https://contoso.com/orders'), '');
  assert.match(validateApiResource('Contoso Orders API'), /Application ID URI/);
  assert.match(validateApiResource(''), /Application ID URI/);
});

test('the timeout is a whole number of seconds from 1 to 60', () => {
  assert.equal(validateTimeout(1), '');
  assert.equal(validateTimeout('60'), '');
  for (const value of [0, 61, 2.5, '', 'ten', -3]) {
    assert.notEqual(validateTimeout(value), '', String(value));
  }
});

test('the default settings have no problems', () => {
  assert.deepEqual(settingsProblems(DEFAULT_SETTINGS), []);
});

test('every problem is listed, each under its setting', () => {
  const problems = settingsProblems({ apiBaseUrl: 'http://example.org', apiResource: 'orders', timeoutSeconds: 0 });
  assert.equal(problems.length, 3);
  assert.match(problems[0], /^API base URL: /);
  assert.match(problems[1], /^API resource: /);
  assert.match(problems[2], /^Timeout: /);
});
