// Starts the demonstration API in this process, on a free port, for the integration tests.

import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { HttpTransport } from '../../src/services/http';

export interface RunningApi {
  url: string;
  stats: { requests: number; aborted: number; byPath: Record<string, number> };
  close(): Promise<void>;
}

interface DemoApiModule {
  createDemoApi(options: object): {
    stats: RunningApi['stats'];
    listen(port?: number): Promise<{ url: string; close(): Promise<void> }>;
  };
}

/** The project root, from temp/test-build/tests/support where this file runs once compiled. */
const ROOT = resolve(__dirname, '..', '..', '..', '..');

export async function startDemoApi(options: object): Promise<RunningApi> {
  const module = (await import(pathToFileURL(resolve(ROOT, 'demo-api', 'server.mjs')).href)) as DemoApiModule;
  const api = module.createDemoApi(options);
  const { url, close } = await api.listen(0);
  return { url, close, stats: api.stats };
}

/**
 * Adds a bearer token to every request. In SharePoint, AadHttpClient does this with a token from
 * Microsoft Entra ID; here a test stands in for it with a token signed by a local key.
 */
export function withBearer(transport: HttpTransport, token: string): HttpTransport {
  return (request) => transport({ ...request, headers: { ...request.headers, Authorization: `Bearer ${token}` } });
}

/** Waits until `condition` holds, for server-side effects that land after the client has returned. */
export async function eventually(condition: () => boolean, timeoutMs = 2000): Promise<boolean> {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    if (condition()) {
      return true;
    }
    await new Promise((r) => setTimeout(r, 10));
  }
  return condition();
}
