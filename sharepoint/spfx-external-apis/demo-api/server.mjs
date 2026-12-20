// The controlled demonstration API: plain Node.js, node:http, no dependencies.
//
// It exists so the service layer can be tested over real HTTP against every answer an API gives:
// data in pages, RFC 9457 problem details, 401 and 403 from real token validation, 404, 429 with
// Retry-After, 5xx, a slow answer, a broken body, a body of the wrong shape, and CORS for one origin.
// The fault endpoints under /api/status, /api/flaky and /api/slow are there to produce each failure
// on demand. It is not Microsoft Entra ID and not a production API.

import { createServer } from 'node:http';
import { validateBearer } from './jwt.mjs';

const ITEMS = Array.from({ length: 12 }, (_, i) => ({
  id: String(i + 1),
  title: `Item ${i + 1}`,
  updated: new Date(Date.UTC(2026, 11, 1 + i, 9, 0, 0)).toISOString()
}));

const MESSAGES = { 400: 'Bad Request', 403: 'Forbidden', 404: 'Not Found', 409: 'Conflict', 429: 'Too Many Requests',
  500: 'Internal Server Error', 502: 'Bad Gateway', 503: 'Service Unavailable', 504: 'Gateway Timeout' };

/**
 * @param {object} options
 * @param {string} options.allowedOrigin   the one origin CORS allows, e.g. https://contoso.sharepoint.com
 * @param {{keys: object[]}} options.jwks  public keys that may sign tokens
 * @param {string} options.issuer
 * @param {string} options.audience
 * @param {string} options.requiredScope
 * @param {() => number} [options.now]
 */
export function createDemoApi(options) {
  const config = { now: Date.now, ...options };
  const stats = { requests: 0, aborted: 0, byPath: {} };
  const flaky = new Map();

  const server = createServer((req, res) => {
    stats.requests += 1;
    const url = new URL(req.url, `http://${req.headers.host}`);
    stats.byPath[url.pathname] = (stats.byPath[url.pathname] || 0) + 1;
    res.on('close', () => { if (!res.writableFinished) stats.aborted += 1; }); // the client went away first
    applyCors(req, res, config.allowedOrigin);
    if (req.method === 'OPTIONS') {
      return preflight(req, res, config.allowedOrigin);
    }
    if (req.method !== 'GET') {
      return problem(res, 405, 'about:blank', 'Method Not Allowed', 'Only GET is implemented.');
    }
    route(url, req, res, config, flaky);
  });

  return {
    stats,
    /** Starts listening; port 0 asks the operating system for a free port. */
    listen(port = 0, host = '127.0.0.1') {
      return new Promise((resolve) => {
        server.listen(port, host, () => {
          const { port: actual } = server.address();
          resolve({
            url: `http://${host}:${actual}`,
            close: () => new Promise((done) => { server.closeAllConnections(); server.close(() => done()); })
          });
        });
      });
    }
  };
}

function route(url, req, res, config, flaky) {
  const path = url.pathname;
  if (path === '/api/items') {
    return page(url, res);
  }
  if (path === '/api/protected/items') {
    return protectedItems(url, req, res, config);
  }
  let m = /^\/api\/status\/(\d{3})$/.exec(path);
  if (m && MESSAGES[m[1]]) {
    const status = Number(m[1]);
    const retryAfter = url.searchParams.get('retryAfter');
    if (retryAfter) res.setHeader('Retry-After', retryAfter);
    return problem(res, status, `https://example.org/problems/http-${status}`, MESSAGES[status],
      `This endpoint always answers ${status}.`);
  }
  if (path === '/api/flaky') {
    return flakyItems(url, res, flaky);
  }
  if (path === '/api/slow') {
    const delay = Math.min(Number(url.searchParams.get('delayMs')) || 1000, 30000);
    const timer = setTimeout(() => page(url, res), delay);
    res.on('close', () => clearTimeout(timer));
    return;
  }
  if (path === '/api/invalid-json') {
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    return res.end('{"value": [{"id": "1", "title": "Trunc');
  }
  if (path === '/api/wrong-shape') {
    return json(res, 200, { items: 'not an array', count: 'twelve' });
  }
  if (path === '/api/sign-in-page') {
    // What a misconfigured proxy or an expired session tends to return: HTML, with a 200.
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
    return res.end('<!doctype html><title>Sign in</title><p>Please sign in.</p>');
  }
  if (path === '/api/foreign-next-link') {
    return json(res, 200, { value: ITEMS.slice(0, 2), nextLink: 'https://other.example.org/api/items?page=2' });
  }
  return problem(res, 404, 'https://example.org/problems/not-found', 'Not Found', `There is no resource at ${path}.`);
}

// #region paged-response
function page(url, res) {
  const pageSize = Number(url.searchParams.get('pageSize') || 5);
  const pageNumber = Number(url.searchParams.get('page') || 1);
  if (!Number.isInteger(pageSize) || pageSize < 1 || pageSize > 50) {
    return problem(res, 400, 'https://example.org/problems/validation', 'The request is not valid',
      'pageSize must be a whole number from 1 to 50.', { errors: { pageSize: ['Must be from 1 to 50.'] } });
  }
  if (!Number.isInteger(pageNumber) || pageNumber < 1) {
    return problem(res, 400, 'https://example.org/problems/validation', 'The request is not valid',
      'page must be a whole number from 1.', { errors: { page: ['Must be 1 or more.'] } });
  }
  const start = (pageNumber - 1) * pageSize;
  const value = ITEMS.slice(start, start + pageSize);
  const body = { value };
  if (start + pageSize < ITEMS.length) {
    const next = new URL(url);
    next.searchParams.set('page', String(pageNumber + 1));
    next.searchParams.set('pageSize', String(pageSize));
    body.nextLink = next.href; // absolute, on this API's own origin
  }
  return json(res, 200, body);
}
// #endregion

function protectedItems(url, req, res, config) {
  const result = validateBearer(req.headers.authorization, config);
  if (!result.ok) {
    const parts = ['Bearer realm="demo-api"'];
    if (result.error) {
      parts.push(`error="${result.error}"`, `error_description="${result.description}"`);
    }
    if (result.error === 'insufficient_scope') {
      parts.push(`scope="${config.requiredScope}"`);
    }
    res.setHeader('WWW-Authenticate', parts.join(', '));
    if (result.status === 403) {
      return problem(res, 403, 'https://example.org/problems/insufficient-scope', 'Forbidden', result.description);
    }
    res.writeHead(401);
    return res.end();
  }
  return page(url, res);
}

function flakyItems(url, res, flaky) {
  const key = url.searchParams.get('key') || 'default';
  const failures = Number(url.searchParams.get('failures') || 1);
  const status = Number(url.searchParams.get('status') || 503);
  const seen = (flaky.get(key) || 0) + 1;
  flaky.set(key, seen);
  if (seen <= failures) {
    const retryAfter = url.searchParams.get('retryAfter');
    if (retryAfter) res.setHeader('Retry-After', retryAfter);
    return problem(res, status, `https://example.org/problems/http-${status}`, MESSAGES[status] || 'Error',
      `Failure ${seen} of ${failures} for key ${key}.`);
  }
  return page(url, res);
}

// #region cors
/** CORS for exactly one origin. It decides what a browser lets the page read; it is not access control. */
function applyCors(req, res, allowedOrigin) {
  res.setHeader('Vary', 'Origin');
  if (req.headers.origin === allowedOrigin) {
    res.setHeader('Access-Control-Allow-Origin', allowedOrigin);
    // Without this, browser code cannot read these headers on a cross-origin response.
    res.setHeader('Access-Control-Expose-Headers', 'Retry-After, WWW-Authenticate');
  }
}

function preflight(req, res, allowedOrigin) {
  if (req.headers.origin !== allowedOrigin) {
    res.writeHead(403); // no Access-Control-Allow-Origin: the browser will not send the real request
    return res.end();
  }
  res.writeHead(204, {
    'Access-Control-Allow-Methods': 'GET',
    'Access-Control-Allow-Headers': 'Authorization, Accept',
    'Access-Control-Max-Age': '600'
  });
  return res.end();
}
// #endregion

function json(res, status, body) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' });
  res.end(JSON.stringify(body));
}

// #region problem-response
function problem(res, status, type, title, detail, extensions = {}) {
  res.writeHead(status, { 'Content-Type': 'application/problem+json; charset=utf-8' });
  res.end(JSON.stringify({ type, title, status, detail, ...extensions }));
}
// #endregion
