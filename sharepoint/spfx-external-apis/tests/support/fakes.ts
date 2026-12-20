// Simulated services for the unit tests: transports that answer from a script, never from a network.

import { HttpRequest, HttpResponseLike, HttpTransport } from '../../src/services/http';

export function response(status: number, body = '', headers: Record<string, string> = {}): HttpResponseLike {
  const lower: Record<string, string> = {};
  Object.keys(headers).forEach((name) => { lower[name.toLowerCase()] = headers[name]; });
  return {
    status,
    headers: { get: (name: string) => lower[name.toLowerCase()] ?? null },
    text: async () => body
  };
}

export function json(status: number, value: unknown, headers: Record<string, string> = {}): HttpResponseLike {
  return response(status, JSON.stringify(value), { 'Content-Type': 'application/json; charset=utf-8', ...headers });
}

export function problemJson(status: number, value: unknown, headers: Record<string, string> = {}): HttpResponseLike {
  return response(status, JSON.stringify(value), { 'Content-Type': 'application/problem+json', ...headers });
}

type Step = HttpResponseLike | Error | ((request: HttpRequest) => Promise<HttpResponseLike>);

/** Answers each request with the next step of the script, and records what it was asked. */
export function scripted(...steps: Step[]): { transport: HttpTransport; calls: HttpRequest[] } {
  const calls: HttpRequest[] = [];
  const transport: HttpTransport = async (request) => {
    calls.push(request);
    const step = steps[Math.min(calls.length - 1, steps.length - 1)];
    if (step instanceof Error) {
      throw step;
    }
    return typeof step === 'function' ? step(request) : step;
  };
  return { transport, calls };
}

/** A transport that never answers and ignores the signal, like a client that does not forward it. */
export const deaf: HttpTransport = () => new Promise<HttpResponseLike>(() => undefined);

/** A transport that never answers on its own but stops when its signal aborts, as fetch does. */
export const listening: HttpTransport = (request) => new Promise<HttpResponseLike>((_, reject) => {
  request.signal.addEventListener('abort', () => reject(new DOMException('The operation was aborted.', 'AbortError')));
});

/** Records the delays the client asks for instead of waiting them out. */
export function recordingSleep(): { sleep: (ms: number, signal?: AbortSignal) => Promise<void>; delays: number[] } {
  const delays: number[] = [];
  return {
    delays,
    sleep: async (ms, signal) => {
      if (signal?.aborted) {
        throw new Error('cancelled');
      }
      delays.push(ms);
    }
  };
}
