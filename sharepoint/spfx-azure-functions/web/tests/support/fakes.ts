// Simulated transports for the unit tests: they answer from a script, never from a network.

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

export function json(status: number, value: unknown): HttpResponseLike {
  return response(status, JSON.stringify(value), { 'Content-Type': 'application/json; charset=utf-8' });
}

/** A refusal written the way the Function writes it: RFC 9457, with the RFC 6750 members. */
export function problem(status: number, members: Record<string, unknown> = {}): HttpResponseLike {
  const challenge = members.error ? `Bearer error="${String(members.error)}"` : 'Bearer';
  return response(status, JSON.stringify({ type: 'about:blank', status, ...members }),
    { 'Content-Type': 'application/problem+json', 'WWW-Authenticate': challenge });
}

/** Answers every request with one step, and records what it was asked. */
export function answering(step: HttpResponseLike | Error): { transport: HttpTransport; calls: HttpRequest[] } {
  const calls: HttpRequest[] = [];
  const transport: HttpTransport = async (request) => {
    calls.push(request);
    if (step instanceof Error) {
      throw step;
    }
    return step;
  };
  return { transport, calls };
}

/** Never answers and ignores the signal, like a client that does not forward it. */
export const deaf: HttpTransport = () => new Promise<HttpResponseLike>(() => undefined);

/** Never answers on its own, but stops when its signal aborts, as fetch does. */
export const listening: HttpTransport = (request) => new Promise<HttpResponseLike>((_, reject) => {
  request.signal.addEventListener('abort', () => reject(new DOMException('The operation was aborted.', 'AbortError')));
});

/** Sends the status line at once and then never finishes the body. */
export const stalledBody: HttpTransport = async () => ({
  status: 200,
  headers: { get: () => 'application/json' },
  text: () => new Promise<string>(() => undefined)
});

export const ORDERS = {
  value: [
    { id: 'SO-1A2B1', title: 'Laptop dock', status: 'Placed', total: 129.5, currency: 'EUR', placed: '2026-12-12' },
    { id: 'SO-3C4D2', title: 'Webcam', status: 'Shipped', total: 64, currency: 'EUR', placed: '2026-12-05' }
  ]
};
