/**
 * The web part's settings, as an editor types them in the property pane, and the checks that keep a
 * secret from being configured into a page that every visitor's browser downloads.
 */

export type SourceKind = 'public' | 'entra' | 'graph' | 'sharepoint';

export interface WebPartSettings {
  source: SourceKind;
  /** Base URL of the demonstration API or your own; used by the public and entra sources. */
  apiBaseUrl: string;
  /** The Entra application the token is requested for: its Application ID URI or client ID. */
  apiResource: string;
  pageSize: number;
  timeoutSeconds: number;
}

export const DEFAULT_SETTINGS: WebPartSettings = {
  source: 'public',
  apiBaseUrl: 'https://api.example.org',
  apiResource: 'api://00000000-0000-0000-0000-000000000000',
  pageSize: 5,
  timeoutSeconds: 10
};

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// #region base-url-validation
/** Returns '' when the value is acceptable, otherwise the message the property pane shows. */
export function validateApiBaseUrl(value: string): string {
  let url: URL;
  try {
    url = new URL(value);
  } catch {
    return 'Enter an absolute URL, for example https://api.example.org.';
  }
  const local = url.hostname === 'localhost' || url.hostname === '127.0.0.1';
  if (url.protocol !== 'https:' && !(local && url.protocol === 'http:')) {
    return 'Use https. Plain http is accepted only for localhost.';
  }
  if (url.username || url.password) {
    return 'Remove the user name and password from the URL.';
  }
  if (url.search || url.hash) {
    // Function keys and subscription keys travel in query strings, and a page's settings are public.
    return 'Remove the query string. A key in a web part setting is readable by everyone who can open the page.';
  }
  return '';
}
// #endregion

export function validateApiResource(value: string): string {
  if (GUID.test(value) || /^api:\/\/[^\s]+$/.test(value) || /^https:\/\/[^\s]+$/.test(value)) {
    return '';
  }
  return 'Enter the Application ID URI (api://...) or the client ID of the API registration.';
}

export function validateWholeNumber(value: string | number, min: number, max: number): string {
  const n = typeof value === 'number' ? value : Number(value);
  if (!/^\d+$/.test(String(value).trim()) || n < min || n > max) {
    return `Enter a whole number from ${min} to ${max}.`;
  }
  return '';
}

/** Every problem with the settings for the chosen source; empty when the web part can run. */
export function settingsProblems(settings: WebPartSettings): string[] {
  const problems: string[] = [];
  if (settings.source === 'public' || settings.source === 'entra') {
    const url = validateApiBaseUrl(settings.apiBaseUrl);
    if (url) {
      problems.push(`API base URL: ${url}`);
    }
  }
  if (settings.source === 'entra') {
    const resource = validateApiResource(settings.apiResource);
    if (resource) {
      problems.push(`API resource: ${resource}`);
    }
  }
  const pageSize = validateWholeNumber(settings.pageSize, 1, 50);
  if (pageSize) {
    problems.push(`Page size: ${pageSize}`);
  }
  const timeout = validateWholeNumber(settings.timeoutSeconds, 1, 60);
  if (timeout) {
    problems.push(`Timeout: ${timeout}`);
  }
  return problems;
}
