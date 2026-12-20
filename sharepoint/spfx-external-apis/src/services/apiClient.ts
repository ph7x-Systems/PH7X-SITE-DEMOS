import { ApiError, errorFromStatus, InvalidReason, Result } from './errors';
import { HeaderValue, HttpMethod, HttpTransport } from './http';
import { DEFAULT_RETRY, isRetryable, nextDelay, parseRetryAfter, RetryPolicy } from './retry';

/** A response whose body has been read, so it can be inspected and mapped without another await. */
export interface ReadResponse {
  status: number;
  headers: { get(name: string): HeaderValue };
  body: string;
}

export interface OutgoingRequest {
  method: HttpMethod;
  url: string;
  headers?: Record<string, string>;
  body?: string;
}

/** What the client reports as it works: enough to trace a call, never a token or a body. */
export type ApiEvent =
  | { type: 'response'; method: HttpMethod; target: string; attempt: number; status: number; durationMs: number }
  | { type: 'failure'; method: HttpMethod; target: string; attempt: number; error: ApiError['kind']; durationMs: number }
  | { type: 'retry'; method: HttpMethod; target: string; attempt: number; delayMs: number };

export interface ApiClientOptions {
  /** Applies to each attempt: from sending the request to the last byte of the body. */
  timeoutMs: number;
  retry?: RetryPolicy;
  /** Injected so tests do not wait in real time. Must settle early, rejecting, when the signal aborts. */
  sleep?: (ms: number, signal?: AbortSignal) => Promise<void>;
  random?: () => number;
  now?: () => number;
  onEvent?: (event: ApiEvent) => void;
}

export interface RequestOptions {
  signal?: AbortSignal;
  headers?: Record<string, string>;
}

const CANCELLED: Result<never> = { ok: false, error: { kind: 'cancelled' } };

function invalid(reason: InvalidReason, detail: string): Result<never> {
  return { ok: false, error: { kind: 'invalidResponse', reason, detail } };
}

/** Origin and path only: query strings can carry identifiers that do not belong in a log. */
function targetOf(url: string): string {
  const cut = url.search(/[?#]/);
  return cut === -1 ? url : url.substring(0, cut);
}

export function abortableSleep(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise<void>((resolve, reject) => {
    if (signal && signal.aborted) {
      reject(new Error('cancelled'));
      return;
    }
    const timer = setTimeout(() => {
      if (signal) {
        signal.removeEventListener('abort', onAbort);
      }
      resolve();
    }, ms);
    function onAbort(): void {
      clearTimeout(timer);
      reject(new Error('cancelled'));
    }
    if (signal) {
      signal.addEventListener('abort', onAbort);
    }
  });
}

export class ApiClient {
  private readonly retry: RetryPolicy;
  private readonly sleep: (ms: number, signal?: AbortSignal) => Promise<void>;
  private readonly random: () => number;
  private readonly now: () => number;

  public constructor(private readonly transport: HttpTransport, private readonly options: ApiClientOptions) {
    this.retry = options.retry || DEFAULT_RETRY;
    this.sleep = options.sleep || abortableSleep;
    this.random = options.random || Math.random;
    this.now = options.now || Date.now;
  }

  // #region get-json
  /** GET a JSON resource and accept it only if `guard` says it has the expected shape. */
  public async getJson<T>(url: string, guard: (value: unknown) => value is T,
                          options: RequestOptions = {}): Promise<Result<T>> {
    const headers: Record<string, string> = { Accept: 'application/json' };
    Object.keys(options.headers || {}).forEach((name) => { headers[name] = options.headers![name]; });
    const sent = await this.send({ method: 'GET', url, headers }, options.signal);
    if (!sent.ok) {
      return sent;
    }
    const contentType = sent.value.headers.get('content-type') || '';
    if (!/^application\/([\w.-]+\+)?json(\s*;|$)/i.test(contentType)) {
      // A sign-in page or a proxy's error page arrives as HTML with a 200: it is not data.
      return invalid('wrongContentType', `Expected JSON, received "${contentType || 'no content type'}".`);
    }
    let parsed: unknown;
    try {
      parsed = JSON.parse(sent.value.body);
    } catch {
      return invalid('notJson', 'The response body is not valid JSON.');
    }
    if (!guard(parsed)) {
      return invalid('wrongShape', 'The JSON does not have the shape this web part expects.');
    }
    return { ok: true, value: parsed };
  }
  // #endregion

  // #region retry-loop
  /** Sends a request, retrying only what is safe to repeat, and maps every failure to an ApiError. */
  public async send(request: OutgoingRequest, caller?: AbortSignal): Promise<Result<ReadResponse>> {
    const target = targetOf(request.url);
    for (let attempt = 1; ; attempt++) {
      const started = this.now();
      const outcome = await this.sendOnce(request, caller);
      const durationMs = this.now() - started;
      let retryAfterMs: number | undefined;
      let result: Result<ReadResponse> = outcome;
      if (outcome.ok) {
        const { status, headers, body } = outcome.value;
        this.emit({ type: 'response', method: request.method, target, attempt, status, durationMs });
        if (status >= 200 && status < 300) {
          return outcome;
        }
        retryAfterMs = parseRetryAfter(headers.get('retry-after'), this.now());
        result = { ok: false, error: errorFromStatus(status, headers, body, retryAfterMs) };
      } else {
        this.emit({ type: 'failure', method: request.method, target, attempt, error: outcome.error.kind, durationMs });
      }
      if (result.ok || !isRetryable(request.method, result.error)) {
        return result;
      }
      const delayMs = nextDelay(attempt, retryAfterMs, this.retry, this.random);
      if (delayMs === undefined) {
        return result;
      }
      this.emit({ type: 'retry', method: request.method, target, attempt, delayMs });
      try {
        await this.sleep(delayMs, caller);
      } catch {
        return CANCELLED;
      }
    }
  }
  // #endregion

  // #region send-once
  /** One attempt, bounded by the timeout and by the caller's signal, whichever comes first. */
  private async sendOnce(request: OutgoingRequest, caller?: AbortSignal): Promise<Result<ReadResponse>> {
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
      const response = await Promise.race([this.transport({ ...request, signal: controller.signal }), abandoned]);
      const body = await Promise.race([response.text(), abandoned]);
      return { ok: true, value: { status: response.status, headers: response.headers, body } };
    } catch (error) {
      if (timedOut) {
        return { ok: false, error: { kind: 'timeout', timeoutMs: this.options.timeoutMs } };
      }
      if (controller.signal.aborted) {
        return CANCELLED;
      }
      // In a browser this is also what a CORS refusal looks like: a TypeError and no status.
      return { ok: false, error: { kind: 'network', message: error instanceof Error ? error.message : String(error) } };
    } finally {
      clearTimeout(timer);
      if (caller) {
        caller.removeEventListener('abort', onCancel);
      }
    }
  }
  // #endregion

  private emit(event: ApiEvent): void {
    if (this.options.onEvent) {
      this.options.onEvent(event);
    }
  }
}
