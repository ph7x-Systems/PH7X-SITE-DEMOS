// Signs JSON Web Tokens for the integration tests with a key pair created for each run.
// The demonstration API verifies them against the public half; Microsoft Entra ID is not involved.

import { createHmac, createSign, generateKeyPairSync, KeyObject } from 'node:crypto';

export const ISSUER = 'https://issuer.example.org/demo';
export const AUDIENCE = 'api://00000000-0000-0000-0000-000000000000';
export const SCOPE = 'Items.Read';

export interface TestKeys {
  kid: string;
  privateKey: KeyObject;
  publicKey: KeyObject;
  jwks: { keys: object[] };
}

export function createKeys(kid: string): TestKeys {
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  return { kid, privateKey, publicKey, jwks: { keys: [{ ...publicKey.export({ format: 'jwk' }), kid, alg: 'RS256', use: 'sig' }] } };
}

const encode = (part: object): string => Buffer.from(JSON.stringify(part)).toString('base64url');

export function claims(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const now = Math.floor(Date.now() / 1000);
  return { iss: ISSUER, aud: AUDIENCE, scp: SCOPE, sub: 'test-user', iat: now, nbf: now, exp: now + 600, ...overrides };
}

export function signRs256(keys: TestKeys, body: Record<string, unknown>): string {
  const unsigned = `${encode({ alg: 'RS256', typ: 'JWT', kid: keys.kid })}.${encode(body)}`;
  return `${unsigned}.${createSign('RSA-SHA256').update(unsigned).sign(keys.privateKey).toString('base64url')}`;
}

/** The algorithm confusion attack: HS256, keyed with the API's public key. The API must refuse it. */
export function signHs256WithPublicKey(keys: TestKeys, body: Record<string, unknown>): string {
  const unsigned = `${encode({ alg: 'HS256', typ: 'JWT', kid: keys.kid })}.${encode(body)}`;
  const secret = keys.publicKey.export({ format: 'pem', type: 'spki' });
  return `${unsigned}.${createHmac('sha256', secret).update(unsigned).digest('base64url')}`;
}
