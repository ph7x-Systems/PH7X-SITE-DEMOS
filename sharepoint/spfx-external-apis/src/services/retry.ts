import { ApiError } from './errors';
import { HeaderValue, HttpMethod } from './http';

export interface RetryPolicy {
  /** Attempts in total, the first one included. 1 means never retry. */
  maxAttempts: number;
  /** First backoff step when the server gave no Retry-After. */
  baseDelayMs: number;
  /** The longest the client will wait. A longer Retry-After is reported, not waited for. */
  maxDelayMs: number;
}

export const DEFAULT_RETRY: RetryPolicy = { maxAttempts: 3, baseDelayMs: 500, maxDelayMs: 8000 };

// #region retry-after
/**
 * Retry-After is either delay-seconds or an HTTP-date (RFC 9110, section 10.2.3).
 * Returns milliseconds from `nowMs`, or undefined when the header is absent or unreadable.
 */
export function parseRetryAfter(value: HeaderValue, nowMs: number): number | undefined {
  if (value === null) {
    return undefined;
  }
  const trimmed = value.trim();
  if (/^\d+$/.test(trimmed)) {
    return parseInt(trimmed, 10) * 1000;
  }
  // Every HTTP-date form starts with a day name; this keeps Date.parse from reading "-5" as a year.
  const date = /^[A-Za-z]{3}/.test(trimmed) ? Date.parse(trimmed) : NaN;
  if (isNaN(date)) {
    return undefined;
  }
  return Math.max(0, date - nowMs);
}
// #endregion

// #region retry-decision
/** RFC 9110, section 9.2.2: repeating these requests has the same intended effect as sending them once. */
const IDEMPOTENT: HttpMethod[] = ['GET', 'HEAD', 'OPTIONS', 'PUT', 'DELETE'];
const TRANSIENT_STATUS = [429, 502, 503, 504];

export function isRetryable(method: HttpMethod, error: ApiError): boolean {
  if (IDEMPOTENT.indexOf(method) === -1) {
    return false; // a POST that timed out may still have been applied
  }
  switch (error.kind) {
    case 'rateLimited':
    case 'network':
      return true;
    case 'server':
      return TRANSIENT_STATUS.indexOf(error.status) !== -1;
    default:
      return false; // 4xx, timeouts, cancellation and invalid bodies do not get better by asking again
  }
}

/**
 * How long to wait before attempt number `attempt + 1`, or undefined to stop.
 * With Retry-After: wait what the server asked plus up to 10% jitter, never past the cap; a Retry-After
 * longer than the cap is not waited for, and the caller reports it instead.
 * Without it: "full jitter", a random delay between zero and the exponential step.
 */
export function nextDelay(attempt: number, retryAfterMs: number | undefined, policy: RetryPolicy,
                          random: () => number): number | undefined {
  if (attempt >= policy.maxAttempts) {
    return undefined;
  }
  if (retryAfterMs !== undefined) {
    if (retryAfterMs > policy.maxDelayMs) {
      return undefined;
    }
    return Math.min(policy.maxDelayMs, retryAfterMs + Math.floor(random() * retryAfterMs * 0.1));
  }
  const step = Math.min(policy.maxDelayMs, policy.baseDelayMs * Math.pow(2, attempt - 1));
  return Math.floor(random() * step);
}
// #endregion

/** For a client that already retries on its own, such as MSGraphClientV3. */
export const NO_RETRY: RetryPolicy = { maxAttempts: 1, baseDelayMs: 0, maxDelayMs: 0 };
