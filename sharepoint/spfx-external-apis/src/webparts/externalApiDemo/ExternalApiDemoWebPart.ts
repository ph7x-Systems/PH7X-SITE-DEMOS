import * as React from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { Log, Version } from '@microsoft/sp-core-library';
import {
  type IPropertyPaneConfiguration,
  PropertyPaneDropdown,
  PropertyPaneSlider,
  PropertyPaneTextField
} from '@microsoft/sp-property-pane';
import { BaseClientSideWebPart } from '@microsoft/sp-webpart-base';

import * as strings from 'ExternalApiDemoWebPartStrings';
import {
  aadHttpClientTransport,
  graphTransport,
  httpClientTransport,
  spHttpClientTransport
} from '../../adapters/spfxTransports';
import { ApiClient, ApiEvent } from '../../services/apiClient';
import { HttpTransport } from '../../services/http';
import {
  createItemsReader,
  demoApiSource,
  graphListsSource,
  ItemsReader,
  sharePointListsSource
} from '../../services/items';
import { NO_RETRY, RetryPolicy } from '../../services/retry';
import {
  settingsProblems,
  SourceKind,
  validateApiBaseUrl,
  validateApiResource,
  WebPartSettings
} from '../../services/settings';
import ErrorBoundary from './components/ErrorBoundary';
import ExternalApiDemo from './components/ExternalApiDemo';

export type IExternalApiDemoWebPartProps = WebPartSettings;

const LOG_SOURCE = 'ExternalApiDemoWebPart';

const SOURCE_LABELS: { [kind in SourceKind]: string } = {
  public: 'Public API through HttpClient',
  entra: 'Microsoft Entra protected API through AadHttpClient',
  graph: 'Microsoft Graph through MSGraphClientV3',
  sharepoint: 'SharePoint REST through SPHttpClient'
};

export default class ExternalApiDemoWebPart extends BaseClientSideWebPart<IExternalApiDemoWebPartProps> {
  private _root: Root | undefined;

  public render(): void {
    const settings: WebPartSettings = { ...this.properties };
    const element = React.createElement(
      ErrorBoundary,
      { onError: (error: Error) => Log.error(LOG_SOURCE, error, this.context.serviceScope) },
      React.createElement(ExternalApiDemo, {
        heading: strings.Heading,
        sourceLabel: SOURCE_LABELS[settings.source] || settings.source,
        problems: settingsProblems(settings),
        createReader: () => this.createReader(settings)
      })
    );
    if (!this._root) {
      this._root = createRoot(this.domElement);
    }
    this._root.render(element);
  }

  // #region choose-client
  /** One client per kind of API: the service layer above it is the same for all four. */
  private async createReader(settings: WebPartSettings): Promise<ItemsReader> {
    const client = (transport: HttpTransport, retry?: RetryPolicy): ApiClient =>
      new ApiClient(transport, {
        timeoutMs: settings.timeoutSeconds * 1000,
        retry,
        onEvent: (event) => this.log(event)
      });
    switch (settings.source) {
      case 'public':
        return createItemsReader(client(httpClientTransport(this.context.httpClient)),
          demoApiSource(settings.apiBaseUrl, '/api/items', settings.pageSize));
      case 'entra': {
        const aad = await this.context.aadHttpClientFactory.getClient(settings.apiResource);
        return createItemsReader(client(aadHttpClientTransport(aad)),
          demoApiSource(settings.apiBaseUrl, '/api/protected/items', settings.pageSize));
      }
      case 'graph': {
        const graph = await this.context.msGraphClientFactory.getClient('3');
        const { site, web } = this.context.pageContext;
        const siteId = `${new URL(web.absoluteUrl).hostname},${site.id.toString()},${web.id.toString()}`;
        // The Graph client's own middleware retries 429, 503 and 504: a second layer would multiply the waits.
        return createItemsReader(client(graphTransport(graph), NO_RETRY), graphListsSource(siteId));
      }
      default:
        return createItemsReader(client(spHttpClientTransport(this.context.spHttpClient)),
          sharePointListsSource(this.context.pageContext.web.absoluteUrl));
    }
  }
  // #endregion

  // #region observability
  /** Method, target without query string, status and timing: never a token, a header or a body. */
  private log(event: ApiEvent): void {
    const scope = this.context.serviceScope;
    if (event.type === 'response') {
      Log.info(LOG_SOURCE, `${event.method} ${event.target} -> ${event.status} in ${event.durationMs} ms ` +
        `(attempt ${event.attempt})`, scope);
    } else if (event.type === 'failure') {
      Log.warn(LOG_SOURCE, `${event.method} ${event.target} failed: ${event.error} after ${event.durationMs} ms ` +
        `(attempt ${event.attempt})`, scope);
    } else {
      Log.warn(LOG_SOURCE, `${event.method} ${event.target}: retrying in ${event.delayMs} ms ` +
        `(after attempt ${event.attempt})`, scope);
    }
  }
  // #endregion

  protected onDispose(): void {
    this._root?.unmount();
    this._root = undefined;
  }

  protected get dataVersion(): Version {
    return Version.parse('1.0');
  }

  protected getPropertyPaneConfiguration(): IPropertyPaneConfiguration {
    return {
      pages: [
        {
          header: { description: strings.PropertyPaneDescription },
          groups: [
            {
              groupName: strings.ConnectionGroupName,
              groupFields: [
                PropertyPaneDropdown('source', {
                  label: strings.SourceFieldLabel,
                  options: (Object.keys(SOURCE_LABELS) as SourceKind[]).map((key) => ({ key, text: SOURCE_LABELS[key] }))
                }),
                PropertyPaneTextField('apiBaseUrl', {
                  label: strings.ApiBaseUrlFieldLabel,
                  description: strings.ApiBaseUrlFieldDescription,
                  onGetErrorMessage: validateApiBaseUrl
                }),
                PropertyPaneTextField('apiResource', {
                  label: strings.ApiResourceFieldLabel,
                  description: strings.ApiResourceFieldDescription,
                  onGetErrorMessage: validateApiResource
                })
              ]
            },
            {
              groupName: strings.BehaviourGroupName,
              groupFields: [
                PropertyPaneSlider('pageSize', { label: strings.PageSizeFieldLabel, min: 1, max: 50 }),
                PropertyPaneSlider('timeoutSeconds', { label: strings.TimeoutFieldLabel, min: 1, max: 60 })
              ]
            }
          ]
        }
      ]
    };
  }
}
