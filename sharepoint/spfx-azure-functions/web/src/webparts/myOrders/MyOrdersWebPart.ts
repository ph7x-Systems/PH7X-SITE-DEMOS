import * as React from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { Log, Version } from '@microsoft/sp-core-library';
import {
  type IPropertyPaneConfiguration,
  PropertyPaneSlider,
  PropertyPaneTextField
} from '@microsoft/sp-property-pane';
import { BaseClientSideWebPart } from '@microsoft/sp-webpart-base';

import * as strings from 'MyOrdersWebPartStrings';
import { aadHttpClientTransport } from '../../adapters/aadTransport';
import { OrdersClient, OrdersOutcome } from '../../services/orders';
import {
  OrdersSettings,
  settingsProblems,
  validateApiBaseUrl,
  validateApiResource
} from '../../services/settings';
import ErrorBoundary from './components/ErrorBoundary';
import MyOrders from './components/MyOrders';

export type IMyOrdersWebPartProps = OrdersSettings;

const LOG_SOURCE = 'MyOrdersWebPart';

export default class MyOrdersWebPart extends BaseClientSideWebPart<IMyOrdersWebPartProps> {
  private _root: Root | undefined;

  public render(): void {
    const settings: OrdersSettings = { ...this.properties };
    const element = React.createElement(
      ErrorBoundary,
      { onError: (error: Error) => Log.error(LOG_SOURCE, error, this.context.serviceScope) },
      React.createElement(MyOrders, {
        heading: strings.Heading,
        problems: settingsProblems(settings),
        createClient: () => this.createClient(settings),
        onOutcome: (outcome: OrdersOutcome) => this.log(outcome)
      })
    );
    if (!this._root) {
      this._root = createRoot(this.domElement);
    }
    this._root.render(element);
  }

  // #region create-client
  /**
   * The resource names the API registration, by its Application ID URI or its client ID. SharePoint
   * asks Microsoft Entra ID for a token for it, under the permission an administrator approved for the
   * whole tenant, and the client attaches that token to every request.
   */
  private async createClient(settings: OrdersSettings): Promise<OrdersClient> {
    const aad = await this.context.aadHttpClientFactory.getClient(settings.apiResource);
    return new OrdersClient(aadHttpClientTransport(aad), settings.apiBaseUrl,
      { timeoutMs: settings.timeoutSeconds * 1000 });
  }
  // #endregion

  // #region observability
  /** The outcome's kind, and its status or error code: never a token, a header or an order. */
  private log(outcome: OrdersOutcome): void {
    const scope = this.context.serviceScope;
    switch (outcome.kind) {
      case 'ok':
        Log.info(LOG_SOURCE, `GET /api/orders -> ${outcome.orders.length} orders`, scope);
        break;
      case 'unauthenticated':
        Log.warn(LOG_SOURCE, `GET /api/orders -> 401 ${outcome.error || 'no error code'}`, scope);
        break;
      case 'unexpectedStatus':
        Log.warn(LOG_SOURCE, `GET /api/orders -> ${outcome.status}`, scope);
        break;
      default:
        Log.warn(LOG_SOURCE, `GET /api/orders -> ${outcome.kind}`, scope);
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
                PropertyPaneTextField('apiBaseUrl', {
                  label: strings.ApiBaseUrlFieldLabel,
                  description: strings.ApiBaseUrlFieldDescription,
                  onGetErrorMessage: validateApiBaseUrl
                }),
                PropertyPaneTextField('apiResource', {
                  label: strings.ApiResourceFieldLabel,
                  description: strings.ApiResourceFieldDescription,
                  onGetErrorMessage: validateApiResource
                }),
                PropertyPaneSlider('timeoutSeconds', { label: strings.TimeoutFieldLabel, min: 1, max: 60 })
              ]
            }
          ]
        }
      ]
    };
  }
}
