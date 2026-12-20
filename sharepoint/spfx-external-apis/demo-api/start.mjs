// Runs the demonstration API on its own, for trying it with curl or from a local page:
//
//   npm run demo-api            (PORT and ALLOWED_ORIGIN may be set in the environment)
//
// It creates a throwaway RSA key pair in memory, publishes the public half as the API's key set and
// prints one token signed with the private half, valid for ten minutes. The key pair is gone when the
// process ends. Nothing here involves Microsoft Entra ID.

import { createSign, generateKeyPairSync, randomUUID } from 'node:crypto';
import { createDemoApi } from './server.mjs';

const ISSUER = 'https://issuer.example.org/demo';
const AUDIENCE = 'api://00000000-0000-0000-0000-000000000000';
const SCOPE = 'Items.Read';

const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
const kid = randomUUID();
const jwks = { keys: [{ ...publicKey.export({ format: 'jwk' }), kid, alg: 'RS256', use: 'sig' }] };

function sign(claims) {
  const encode = (part) => Buffer.from(JSON.stringify(part)).toString('base64url');
  const unsigned = `${encode({ alg: 'RS256', typ: 'JWT', kid })}.${encode(claims)}`;
  const signature = createSign('RSA-SHA256').update(unsigned).sign(privateKey).toString('base64url');
  return `${unsigned}.${signature}`;
}

const api = createDemoApi({
  allowedOrigin: process.env.ALLOWED_ORIGIN || 'https://contoso.sharepoint.com',
  jwks,
  issuer: ISSUER,
  audience: AUDIENCE,
  requiredScope: SCOPE
});
const { url } = await api.listen(Number(process.env.PORT || 7071));
const now = Math.floor(Date.now() / 1000);
const token = sign({ iss: ISSUER, aud: AUDIENCE, scp: SCOPE, sub: 'local-demo-user', iat: now, nbf: now, exp: now + 600 });

console.log(`Demonstration API listening on ${url} (a local stand-in, not Microsoft Entra ID)`);
console.log(`  curl ${url}/api/items?pageSize=5`);
console.log(`  curl -H "Authorization: Bearer <token>" ${url}/api/protected/items`);
console.log(`Token for /api/protected/items, valid for ten minutes:\n${token}`);
