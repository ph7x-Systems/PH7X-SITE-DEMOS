import {
  AadHttpClient,
  HttpClient,
  IHttpClientOptions,
  MSGraphClientV3,
  SPHttpClient
} from '@microsoft/sp-http';
import type { GraphRequest, ResponseType } from '@microsoft/microsoft-graph-client';
import { HttpRequest, HttpResponseLike, HttpTransport } from '../services/http';

/*
 * These adapters run only inside SharePoint: each client comes from the web part context. They are
 * covered by TypeScript compilation and the SPFx project build, not by the tests in this project.
 */

/** IHttpClientOptions extends the Fetch API's RequestInit, so `signal` is accepted by the type. */
function toOptions(request: HttpRequest): IHttpClientOptions {
  return { method: request.method, headers: request.headers, body: request.body, signal: request.signal };
}

// #region spfx-adapters
/** An anonymous API. HttpClient sends no SharePoint cookies and no token. */
export function httpClientTransport(client: HttpClient): HttpTransport {
  return (request) => client.fetch(request.url, HttpClient.configurations.v1, toOptions(request));
}

/** An API protected by Microsoft Entra ID. The client was created for one resource and attaches its token. */
export function aadHttpClientTransport(client: AadHttpClient): HttpTransport {
  return (request) => client.fetch(request.url, AadHttpClient.configurations.v1, toOptions(request));
}

/** SharePoint REST in the same tenant, with the user's SharePoint session. */
export function spHttpClientTransport(client: SPHttpClient): HttpTransport {
  return (request) => client.fetch(request.url, SPHttpClient.configurations.v1, toOptions(request));
}
// #endregion

// #region graph-adapter
/**
 * Microsoft Graph. ResponseType RAW returns the Fetch API response for every status, so the service
 * layer maps Graph's errors exactly as it maps any other API's.
 */
export function graphTransport(client: MSGraphClientV3): HttpTransport {
  return async (request): Promise<HttpResponseLike> => {
    let call: GraphRequest = client.api(request.url)
      .responseType('raw' as ResponseType)
      .option('signal', request.signal);
    if (request.headers) {
      call = call.headers(request.headers);
    }
    switch (request.method) {
      case 'GET': return call.get();
      case 'POST': return call.post(request.body);
      case 'PUT': return call.put(request.body);
      case 'PATCH': return call.patch(request.body);
      case 'DELETE': return call.delete();
      default: throw new Error(`${request.method} is not supported by this adapter.`);
    }
  };
}
// #endregion
