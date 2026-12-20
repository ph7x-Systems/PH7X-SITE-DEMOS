/**
 * The web part's settings, as an editor types them in the property pane, and the checks that keep a
 * function key from being configured into a page that every visitor's browser downloads.
 */

export interface OrdersSettings {
  /** The Function App's base URL, for example https://contoso-orders.azurewebsites.net */
  apiBaseUrl: string;
  /** The API registration the token is requested for: its Application ID URI or its client ID. */
  apiResource: string;
  timeoutSeconds: number;
}

export const DEFAULT_SETTINGS: OrdersSettings = {
  apiBaseUrl: 'https://contoso-orders.azurewebsites.net',
  apiResource: 'api://00000000-0000-0000-0000-000000000000',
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
    return 'Enter an absolute URL, for example https://contoso-orders.azurewebsites.net.';
  }
  const local = url.hostname === 'localhost' || url.hostname === '127.0.0.1';
  if (url.protocol !== 'https:' && !(local && url.protocol === 'http:')) {
    return 'Use https. Plain http is accepted only for localhost.';
  }
  if (url.username || url.password) {
    return 'Remove the user name and password from the URL.';
  }
  if (url.searchParams.has('code')) {
    // A web part's settings are part of the page, so a function key here is published to every reader.
    return 'Remove the function key (code=). Everyone who can open the page can read it, and this API ' +
      'is protected by Microsoft Entra ID instead.';
  }
  if (url.search || url.hash) {
    return 'Remove the query string and the fragment. The web part adds the path it calls.';
  }
  return '';
}
// #endregion

export function validateApiResource(value: string): string {
  if (GUID.test(value) || /^api:\/\/\S+$/.test(value) || /^https:\/\/\S+$/.test(value)) {
    return '';
  }
  return 'Enter the Application ID URI (api://...) or the client ID of the API registration.';
}

export function validateTimeout(value: string | number): string {
  const n = typeof value === 'number' ? value : Number(value);
  if (!/^\d+$/.test(String(value).trim()) || n < 1 || n > 60) {
    return 'Enter a whole number of seconds from 1 to 60.';
  }
  return '';
}

/** Every problem with the settings; empty when the web part can call the API. */
export function settingsProblems(settings: OrdersSettings): string[] {
  const problems: string[] = [];
  const url = validateApiBaseUrl(settings.apiBaseUrl);
  if (url) {
    problems.push(`API base URL: ${url}`);
  }
  const resource = validateApiResource(settings.apiResource);
  if (resource) {
    problems.push(`API resource: ${resource}`);
  }
  const timeout = validateTimeout(settings.timeoutSeconds);
  if (timeout) {
    problems.push(`Timeout: ${timeout}`);
  }
  return problems;
}
