/**
 * The contract between the service layer and whatever sends HTTP requests.
 *
 * The service layer never imports an SPFx client. It depends on this narrow, fetch-like shape, and the
 * adapters in src/adapters turn HttpClient, AadHttpClient, MSGraphClientV3, SPHttpClient or the browser's
 * own fetch into it. That is what lets the same code run in SharePoint and in Node.js tests.
 */

// #region transport-contract
export type HttpMethod = 'GET' | 'HEAD' | 'OPTIONS' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';

/** What `Headers.get` returns in the Fetch API: the value, or null when the header is absent. */
// eslint-disable-next-line @rushstack/no-new-null
export type HeaderValue = string | null;

/** The only parts of a response the service layer reads. */
export interface HttpResponseLike {
  readonly status: number;
  readonly headers: { get(name: string): HeaderValue };
  text(): Promise<string>;
}

export interface HttpRequest {
  readonly method: HttpMethod;
  readonly url: string;
  readonly headers?: Readonly<Record<string, string>>;
  readonly body?: string;
  /** Always present: the client aborts it on timeout or when the caller cancels. */
  readonly signal: AbortSignal;
}

/** Resolves for every HTTP status; rejects only when no response arrived. */
export type HttpTransport = (request: HttpRequest) => Promise<HttpResponseLike>;
// #endregion
