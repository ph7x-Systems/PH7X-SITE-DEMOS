import { ApiError } from './errors';

export interface ErrorDescription {
  title: string;
  detail?: string;
  /** Whether a Try again button makes sense for this failure. */
  canRetry: boolean;
}

function assertNever(value: never): never {
  throw new Error(`Unhandled error kind: ${JSON.stringify(value)}`);
}

// #region describe-error
/**
 * The sentence the user reads for each failure. The switch is exhaustive: adding a kind to ApiError
 * without a message here is a compile error, not a blank box at run time.
 */
export function describeError(error: ApiError): ErrorDescription {
  switch (error.kind) {
    case 'badRequest':
      return { title: 'The API rejected the request.', detail: problemText(error.problem), canRetry: false };
    case 'unauthorized':
      return { title: 'You are not signed in to this API, or your sign-in has expired.', canRetry: true };
    case 'forbidden':
      return { title: 'You are signed in, but not allowed to read this data.', detail: problemText(error.problem),
        canRetry: false };
    case 'notFound':
      return { title: 'The API has no such resource.', detail: problemText(error.problem), canRetry: false };
    case 'rateLimited':
      return {
        title: 'The API is limiting requests.',
        detail: error.retryAfterMs !== undefined ? `Try again in ${Math.ceil(error.retryAfterMs / 1000)} seconds.` : undefined,
        canRetry: true
      };
    case 'server':
      return { title: `The API failed (HTTP ${error.status}).`, detail: problemText(error.problem), canRetry: true };
    case 'unexpectedStatus':
      return { title: `The API answered HTTP ${error.status}.`, detail: problemText(error.problem), canRetry: false };
    case 'timeout':
      return { title: `The API did not answer within ${error.timeoutMs / 1000} seconds.`, canRetry: true };
    case 'cancelled':
      return { title: 'Cancelled.', canRetry: true };
    case 'network':
      return {
        title: 'The API could not be reached.',
        detail: 'The network failed, or the browser blocked the response (check CORS for this origin).',
        canRetry: true
      };
    case 'invalidResponse':
      return { title: 'The API answered with something this web part cannot read.', detail: error.detail,
        canRetry: false };
    default:
      return assertNever(error);
  }
}
// #endregion

function problemText(problem: { title?: string; detail?: string } | undefined): string | undefined {
  if (!problem) {
    return undefined;
  }
  return [problem.title, problem.detail].filter((part) => !!part).join(' ') || undefined;
}
