import { HttpTransport } from '../services/http';

// #region fetch-transport
/**
 * The platform's own fetch. Appropriate for an anonymous API outside SPFx, and for the tests, which
 * run in Node.js. Not appropriate inside SPFx for SharePoint REST (SPHttpClient owns the session and the
 * request digest) or for an Entra-protected API (AadHttpClient owns the token): there, use the SPFx clients.
 */
export function fetchTransport(
  fetchImpl: (url: string, init: RequestInit) => Promise<Response> = (url, init) => fetch(url, init)
): HttpTransport {
  return (request) => fetchImpl(request.url, {
    method: request.method,
    headers: request.headers,
    body: request.body,
    signal: request.signal,
    credentials: 'omit' // no cookies to a third party
  });
}
// #endregion
