import { HeaderValue, HttpTransport } from './http';

/**
 * The client for the Function's one operation, GET /api/orders. It knows nothing about SharePoint: it
 * receives a transport, and the web part hands it one that carries an Entra ID token.
 */

// #region orders-outcome
/** One order, as the Function serializes it. */
export interface Order {
  id: string;
  title: string;
  status: string;
  total: number;
  currency: string;
  /** A calendar date, YYYY-MM-DD. */
  placed: string;
}

/** Every way the call can end, each with only the data that ending carries. */
export type OrdersOutcome =
  | { kind: 'ok'; orders: Order[] }
  // 401: no token reached the Function, or the Function or App Service authentication refused it.
  | { kind: 'unauthenticated'; error?: string }
  // 403 naming a scope: the token is valid, and does not carry the scope the Function requires.
  | { kind: 'insufficientScope'; scope?: string }
  // 403 without one: a refusal from something in front of the code, such as App Service authentication.
  | { kind: 'forbidden' }
  // No status at all: no token, no network, or a browser that blocked the response under CORS.
  | { kind: 'noResponse'; message: string }
  | { kind: 'timeout'; timeoutMs: number }
  | { kind: 'cancelled' }
  | { kind: 'unexpectedStatus'; status: number }
  | { kind: 'invalidResponse'; detail: string };
// #endregion

export interface OrdersClientOptions {
  /** From sending the request to the last byte of the body. */
  timeoutMs: number;
}

type Received =
  | { kind: 'response'; status: number; contentType: HeaderValue; body: string }
  | Extract<OrdersOutcome, { kind: 'noResponse' | 'timeout' | 'cancelled' }>;

type JsonRecord = { [key: string]: unknown };

const CANCELLED: Received = { kind: 'cancelled' };
const DATE = /^\d{4}-\d{2}-\d{2}$/;

function isRecord(value: unknown): value is JsonRecord {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isOrder(value: unknown): value is Order {
  return isRecord(value) &&
    typeof value.id === 'string' && typeof value.title === 'string' && typeof value.status === 'string' &&
    typeof value.total === 'number' && isFinite(value.total) &&
    typeof value.currency === 'string' && /^[A-Z]{3}$/.test(value.currency) &&
    typeof value.placed === 'string' && DATE.test(value.placed);
}

function mediaType(contentType: HeaderValue): string {
  return (contentType || '').split(';')[0].trim().toLowerCase();
}

// #region read-refusal
/**
 * The refusal as the Function writes it: an RFC 9457 body that repeats the RFC 6750 error code and
 * scope. A cross-origin script cannot read WWW-Authenticate unless the server exposes it, and the
 * Function App's CORS settings have no way to expose a header, so the body is where the code is read.
 */
function readRefusal(contentType: HeaderValue, body: string): { error?: string; scope?: string } {
  if (mediaType(contentType) !== 'application/problem+json') {
    return {};
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(body);
  } catch {
    return {};
  }
  if (!isRecord(parsed)) {
    return {};
  }
  return {
    error: typeof parsed.error === 'string' ? parsed.error : undefined,
    scope: typeof parsed.scope === 'string' ? parsed.scope : undefined
  };
}
// #endregion

function readOrders(contentType: HeaderValue, body: string): OrdersOutcome {
  const type = mediaType(contentType);
  if (type !== 'application/json') {
    // A sign-in page, or a proxy's error page, arrives as HTML with a 200: it is not data.
    return { kind: 'invalidResponse', detail: `Expected JSON, received "${type || 'no content type'}".` };
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(body);
  } catch {
    return { kind: 'invalidResponse', detail: 'The response body is not valid JSON.' };
  }
  if (!isRecord(parsed) || !Array.isArray(parsed.value) || !parsed.value.every(isOrder)) {
    return { kind: 'invalidResponse', detail: 'The JSON does not have the shape this web part expects.' };
  }
  return { kind: 'ok', orders: parsed.value };
}

export class OrdersClient {
  private readonly ordersUrl: string;

  public constructor(private readonly transport: HttpTransport, apiBaseUrl: string,
                     private readonly options: OrdersClientOptions) {
    // Resolved against the base with a trailing slash, so a base URL with a path keeps it.
    this.ordersUrl = new URL('api/orders', apiBaseUrl.replace(/\/*$/, '/')).toString();
  }

  // #region list-orders
  /** The signed-in user's orders, or the reason there are none to show. */
  public async listMyOrders(caller?: AbortSignal): Promise<OrdersOutcome> {
    const received = await this.get(caller);
    if (received.kind !== 'response') {
      return received;
    }
    const { status, contentType, body } = received;
    if (status === 200) {
      return readOrders(contentType, body);
    }
    const refusal = readRefusal(contentType, body);
    if (status === 401) {
      return { kind: 'unauthenticated', error: refusal.error };
    }
    if (status === 403) {
      return refusal.error === 'insufficient_scope'
        ? { kind: 'insufficientScope', scope: refusal.scope }
        : { kind: 'forbidden' };
    }
    return { kind: 'unexpectedStatus', status };
  }
  // #endregion

  // #region timeout-and-cancel
  /** One attempt, bounded by the timeout and by the caller's signal, whichever ends first. */
  private async get(caller?: AbortSignal): Promise<Received> {
    if (caller && caller.aborted) {
      return CANCELLED;
    }
    const controller = new AbortController();
    let timedOut = false;
    const timer = setTimeout(() => { timedOut = true; controller.abort(); }, this.options.timeoutMs);
    const onCancel = (): void => controller.abort();
    if (caller) {
      caller.addEventListener('abort', onCancel);
    }
    // Settles when the controller aborts, so a transport that ignores the signal cannot hold the caller.
    const abandoned = new Promise<never>((resolve, reject) => {
      controller.signal.addEventListener('abort', () => reject(new Error('aborted')));
    });
    abandoned.catch(() => undefined);
    try {
      const response = await Promise.race([
        this.transport({
          method: 'GET',
          url: this.ordersUrl,
          headers: { Accept: 'application/json' },
          signal: controller.signal
        }),
        abandoned
      ]);
      const body = await Promise.race([response.text(), abandoned]);
      return { kind: 'response', status: response.status, contentType: response.headers.get('content-type'), body };
    } catch (error) {
      if (timedOut) {
        return { kind: 'timeout', timeoutMs: this.options.timeoutMs };
      }
      if (controller.signal.aborted) {
        return CANCELLED;
      }
      // A failed token request, a failed network and a CORS refusal all end here, without a status.
      return { kind: 'noResponse', message: error instanceof Error ? error.message : String(error) };
    } finally {
      clearTimeout(timer);
      if (caller) {
        caller.removeEventListener('abort', onCancel);
      }
    }
  }
  // #endregion
}
