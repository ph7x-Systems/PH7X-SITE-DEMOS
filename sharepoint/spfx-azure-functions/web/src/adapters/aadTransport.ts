import { AadHttpClient, IHttpClientOptions } from '@microsoft/sp-http';
import { HttpTransport } from '../services/http';

/*
 * This adapter runs only inside SharePoint: the client comes from the web part context. It is covered
 * by TypeScript compilation and the SPFx project build, not by the tests in this project.
 */

// #region aad-transport
/**
 * The Function behind Microsoft Entra ID. The client was created for one resource, and it asks Entra ID
 * for a token for that resource and attaches it to every request. IHttpClientOptions extends the Fetch
 * API's RequestInit, so the signal travels with the request.
 */
export function aadHttpClientTransport(client: AadHttpClient): HttpTransport {
  return (request) => {
    const options: IHttpClientOptions = {
      method: request.method,
      headers: request.headers,
      body: request.body,
      signal: request.signal
    };
    return client.fetch(request.url, AadHttpClient.configurations.v1, options);
  };
}
// #endregion
