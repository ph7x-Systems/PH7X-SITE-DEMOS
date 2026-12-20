import { OrdersOutcome } from './orders';

export interface OutcomeDescription {
  /** The sentence the reader of the page sees. */
  title: string;
  /** What the person who runs the API should check; the reader of the page cannot fix it. */
  forAdministrator?: string;
  /** Whether a Try again button makes sense. */
  canRetry: boolean;
}

type Failure = Exclude<OrdersOutcome, { kind: 'ok' }>;

function assertNever(value: never): never {
  throw new Error(`Unhandled outcome: ${JSON.stringify(value)}`);
}

// #region describe-outcome
/**
 * Every refusal names the layer that produced it, because each one is fixed in a different place: the
 * API registration, the SharePoint admin center, the Function App's CORS, or the Function's settings.
 * The switch is exhaustive: a new kind without a message here is a compile error.
 */
export function describeOutcome(outcome: Failure): OutcomeDescription {
  switch (outcome.kind) {
    case 'unauthenticated':
      return outcome.error === 'invalid_token'
        ? {
          title: 'The API refused your sign-in token.',
          forAdministrator: 'The Function received a token and rejected it. Check that the API registration ' +
            'issues v2 access tokens (requestedAccessTokenVersion 2), and that the web part requests a token ' +
            'for the same registration whose client ID the Function validates.',
          canRetry: false
        }
        : {
          title: 'The API did not receive a sign-in token.',
          forAdministrator: 'No token reached the Function code, or App Service authentication refused the ' +
            'request before the code ran. The Function App\'s log shows which.',
          canRetry: true
        };
    case 'insufficientScope':
      return {
        title: 'You are signed in, but this page is not allowed to read your orders yet.',
        forAdministrator: `The token does not carry the ${outcome.scope || 'required'} scope. Approve the ` +
          'web part\'s permission request on the API access page of the SharePoint admin center.',
        canRetry: false
      };
    case 'forbidden':
      return {
        title: 'The API refused this request.',
        forAdministrator: 'A check in front of the Function code answered 403, for example App Service ' +
          'authentication accepting only the client applications it lists.',
        canRetry: false
      };
    case 'noResponse':
      return {
        title: 'The API could not be reached.',
        forAdministrator: 'No status arrived. SharePoint could not get a token (a permission request that is ' +
          'not approved), the network failed, or the Function App\'s CORS does not allow this site\'s origin. ' +
          `The browser's developer tools show which. The error was: ${outcome.message}`,
        canRetry: true
      };
    case 'timeout':
      return { title: `The API did not answer within ${outcome.timeoutMs / 1000} seconds.`, canRetry: true };
    case 'cancelled':
      return { title: 'Cancelled.', canRetry: true };
    case 'unexpectedStatus':
      return {
        title: `The API answered HTTP ${outcome.status}.`,
        forAdministrator: outcome.status === 404
          ? 'Check the API base URL: the web part calls /api/orders below it.'
          : outcome.status === 503
            ? 'The Function answers 503 when it cannot read the signing keys Microsoft Entra ID publishes. ' +
              'If it lasts, check its EntraApi__TenantId setting and its outbound network access.'
            : undefined,
        canRetry: outcome.status >= 500 || outcome.status === 429
      };
    case 'invalidResponse':
      return {
        title: 'The API answered with something this web part cannot read.',
        forAdministrator: outcome.detail,
        canRetry: false
      };
    default:
      return assertNever(outcome);
  }
}
// #endregion
