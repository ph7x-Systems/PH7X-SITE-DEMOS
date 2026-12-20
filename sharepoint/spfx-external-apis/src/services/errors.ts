import { HeaderValue } from './http';
import { isRecord, JsonRecord } from './validation';

// #region api-error-union
/** RFC 9457 problem details, as far as this client reads them. */
export interface ProblemDetails {
  type: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  /** Members the API added beyond the five the RFC defines. */
  extensions: JsonRecord;
}

/** Every way a call can fail, each with only the data that failure carries. */
export type ApiError =
  | { kind: 'badRequest'; status: 400; problem?: ProblemDetails }
  | { kind: 'unauthorized'; status: 401; challenge?: string }
  | { kind: 'forbidden'; status: 403; challenge?: string; problem?: ProblemDetails }
  | { kind: 'notFound'; status: 404; problem?: ProblemDetails }
  | { kind: 'rateLimited'; status: 429; retryAfterMs?: number }
  | { kind: 'server'; status: number; problem?: ProblemDetails }
  | { kind: 'unexpectedStatus'; status: number; problem?: ProblemDetails }
  | { kind: 'timeout'; timeoutMs: number }
  | { kind: 'cancelled' }
  | { kind: 'network'; message: string }
  | { kind: 'invalidResponse'; reason: InvalidReason; detail: string };

export type InvalidReason = 'notJson' | 'wrongShape' | 'wrongContentType' | 'untrustedLink';

export type Result<T> = { ok: true; value: T } | { ok: false; error: ApiError };
// #endregion

// #region problem-details
const PROBLEM_MEMBERS = ['type', 'title', 'status', 'detail', 'instance'];

/**
 * Reads an RFC 9457 body. Returns undefined unless the media type is application/problem+json and
 * every standard member that is present has the type the RFC gives it.
 */
export function readProblem(contentType: HeaderValue, body: string): ProblemDetails | undefined {
  if (!contentType || contentType.toLowerCase().indexOf('application/problem+json') !== 0) {
    return undefined;
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(body);
  } catch {
    return undefined;
  }
  if (!isRecord(parsed)) {
    return undefined;
  }
  const optionalString = (v: unknown): boolean => v === undefined || typeof v === 'string';
  if (!optionalString(parsed.type) || !optionalString(parsed.title) || !optionalString(parsed.detail) ||
      !optionalString(parsed.instance) || (parsed.status !== undefined && typeof parsed.status !== 'number')) {
    return undefined;
  }
  const extensions: JsonRecord = {};
  Object.keys(parsed).forEach((key) => {
    if (PROBLEM_MEMBERS.indexOf(key) === -1) {
      extensions[key] = parsed[key];
    }
  });
  return {
    type: (parsed.type as string | undefined) || 'about:blank', // the RFC's default
    title: parsed.title as string | undefined,
    status: parsed.status as number | undefined,
    detail: parsed.detail as string | undefined,
    instance: parsed.instance as string | undefined,
    extensions
  };
}
// #endregion

// #region status-mapping
/** Maps a response that is not 2xx to the error the UI will show. */
export function errorFromStatus(status: number, headers: { get(name: string): HeaderValue },
                                body: string, retryAfterMs: number | undefined): ApiError {
  const problem = readProblem(headers.get('content-type'), body);
  const challenge = headers.get('www-authenticate') || undefined;
  switch (status) {
    case 400: return { kind: 'badRequest', status: 400, problem };
    case 401: return { kind: 'unauthorized', status: 401, challenge };
    case 403: return { kind: 'forbidden', status: 403, challenge, problem };
    case 404: return { kind: 'notFound', status: 404, problem };
    case 429: return { kind: 'rateLimited', status: 429, retryAfterMs };
    default:
      return status >= 500 ? { kind: 'server', status, problem } : { kind: 'unexpectedStatus', status, problem };
  }
}
// #endregion
