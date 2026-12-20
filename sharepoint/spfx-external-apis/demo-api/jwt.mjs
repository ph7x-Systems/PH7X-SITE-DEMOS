// Bearer token validation for the demonstration API, with node:crypto and nothing else.
//
// This is a local stand-in for Microsoft Entra ID, written so the checks an API must make are visible:
// signature against a JSON Web Key Set, algorithm, audience, issuer, lifetime and scope. A real API
// reads the issuer's keys from its OpenID Connect metadata and should use a maintained library or its
// platform's middleware (Microsoft.Identity.Web, API Management's validate-jwt) rather than this file.

import { createPublicKey, verify } from 'node:crypto';

function decodeSegment(segment) {
  return JSON.parse(Buffer.from(segment, 'base64url').toString('utf8'));
}

// #region validate-bearer
/**
 * Returns { ok: true, claims } or { ok: false, status, error, description }.
 * 401 for a missing or invalid token, 403 for a valid token without the required scope (RFC 6750).
 */
export function validateBearer(authorization, { jwks, issuer, audience, requiredScope, now, skewSeconds = 60 }) {
  if (!authorization) {
    return { ok: false, status: 401 }; // no token: a challenge without an error code (RFC 6750, 3.1)
  }
  const match = /^Bearer ([A-Za-z0-9_-]+)\.([A-Za-z0-9_-]+)\.([A-Za-z0-9_-]+)$/.exec(authorization);
  if (!match) {
    return invalid('The Authorization header is not a bearer JWT.');
  }
  const [, head, body, signature] = match;
  let header, claims;
  try {
    header = decodeSegment(head);
    claims = decodeSegment(body);
  } catch {
    return invalid('The token is not valid JSON.');
  }
  if (header.alg !== 'RS256') {
    return invalid(`Algorithm ${header.alg} is not accepted.`); // never "none", never a symmetric key
  }
  const jwk = jwks.keys.find((key) => key.kid === header.kid);
  if (!jwk) {
    return invalid('The signing key is unknown.');
  }
  const signed = verify('RSA-SHA256', Buffer.from(`${head}.${body}`), createPublicKey({ key: jwk, format: 'jwk' }),
    Buffer.from(signature, 'base64url'));
  if (!signed) {
    return invalid('The signature does not verify.');
  }
  // #endregion

  // #region validate-claims
  // Only a token whose signature verified gets this far: its claims can now be believed.
  const seconds = Math.floor(now() / 1000);
  const audiences = Array.isArray(claims.aud) ? claims.aud : [claims.aud];
  if (!audiences.includes(audience)) {
    return invalid('The token was issued for another audience.');
  }
  if (claims.iss !== issuer) {
    return invalid('The token was issued by another issuer.');
  }
  if (typeof claims.exp !== 'number' || claims.exp + skewSeconds <= seconds) {
    return invalid('The token has expired.');
  }
  if (typeof claims.nbf === 'number' && claims.nbf - skewSeconds > seconds) {
    return invalid('The token is not valid yet.');
  }
  const scopes = typeof claims.scp === 'string' ? claims.scp.split(' ') : [];
  if (!scopes.includes(requiredScope)) {
    return { ok: false, status: 403, error: 'insufficient_scope', description: `The ${requiredScope} scope is required.` };
  }
  return { ok: true, claims };
}

function invalid(description) {
  return { ok: false, status: 401, error: 'invalid_token', description };
}
// #endregion
