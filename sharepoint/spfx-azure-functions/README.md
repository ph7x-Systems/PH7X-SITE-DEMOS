# SPFx and an Azure Function protected by Microsoft Entra ID: the example

A SharePoint Framework web part that shows the signed-in user's orders, and the Azure Functions API
it calls. The web part asks SharePoint for an access token through `AadHttpClient`; the function
validates that token itself, with the signing keys Microsoft Entra ID publishes, and serves only
the orders of the user the token names. No function key, client secret or connection string is
involved anywhere, and a function key typed into the web part's settings is refused.

It accompanies the article *SPFx and Azure Functions with Microsoft Entra ID: the Token, the
Function App and Its Keys*. The article quotes this code by region (`#region name` in C#,
`// #region name` in TypeScript and Bicep); every quoted block is the region as it stands here.

The domain is invented (Contoso orders). The API serves demonstration data derived from the
caller's object ID; nothing here comes from a real system.

## Prerequisites

- For the API: the .NET 10 SDK. `global.json` asks for 10.0.100 and rolls forward to the latest
  installed feature band.
- For the web part: Node.js 22.14 or later on 22, or Node.js 24 or 26, with npm, as SharePoint
  Framework 1.24.2 supports.
- Nothing else for the builds and the tests: they need no tenant, subscription or network beyond
  the package registries.
- To run the API on your machine (optional): Azure Functions Core Tools 4.x and curl.
- To compile the template (optional): the Azure CLI with Bicep (`az bicep build`).
- To use it for real: a Microsoft 365 tenant where you can register an application, deploy an
  SPFx package to the app catalog and approve an API permission request, and an Azure
  subscription where you can create a function app and role assignments.

## Versions

| Component | Version | Part |
| --- | --- | --- |
| Azure.Functions.Sdk (MSBuild project SDK) | 1.1.0 | api |
| Microsoft.Azure.Functions.Worker | 2.52.0 | api |
| Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore | 2.1.1 | api |
| Microsoft.IdentityModel.JsonWebTokens | 8.25.0 | api |
| Microsoft.IdentityModel.Protocols.OpenIdConnect | 8.25.0 | api |
| Microsoft.Bcl.Cryptography (transitive, pinned) | 10.0.16 | api |
| Microsoft.NET.Test.Sdk | 18.13.0 | api tests |
| xunit / xunit.runner.visualstudio | 2.9.3 / 4.0.2 | api tests |
| Microsoft.Extensions.Diagnostics.Testing | 11.1.0 | api tests |
| Microsoft.Extensions.TimeProvider.Testing | 11.1.0 | api tests |
| SharePoint Framework (`@microsoft/sp-*`) | 1.24.2 | web |
| React / Fluent UI React | 18.3.1 / 8.125.11 | web |
| TypeScript | 5.8.3 | web |
| Heft | 1.3.2 | web |

The API's versions are set once, in `api/Directory.Packages.props` (central package management),
and every project commits its `packages.lock.json`. `Microsoft.Bcl.Cryptography` is pinned to
10.0.16 because the version the JWT library brings, 10.0.2, is affected by GHSA-jhxf-6qff-p2jg;
the comment in that file says when the pin can go. The web part commits `package-lock.json`;
`package.json` overrides `semver` 7 below 7.8.6 (GHSA-rfgr-cjwv-66j6), because an SPFx dependency
declares `~7.7.4`, which excludes the fixed release.

Built and tested on 19 December 2026 with .NET SDK 10.0.405, Node.js 22.23.5, npm 10.9.9, Azure
Functions Core Tools 4.17.0 and Bicep 0.50.24.

## Project layout

```text
api/                        the Azure Functions API (.NET 10 isolated worker)
  OrdersApi.slnx
  src/Contoso.Orders/
    Auth/                   options, token validation, the access decision
    Http/                   problem details and the RFC 6750 challenge
    Orders/                 the function and the demonstration store
    Hosting/                service registration
    local.settings.sample.json
  tests/Contoso.Orders.Tests/
  scripts/local-check.sh    the API under the local Functions host
web/                        the SPFx 1.24.2 web part
  config/package-solution.json   the API permission request
  src/services/             the orders client, settings, messages
  src/adapters/             AadHttpClient as a transport
  src/webparts/myOrders/    the web part and its component
  tests/                    node:test unit tests
infra/main.bicep            Flex Consumption function app, hardened
```

## Install

```bash
cd api && dotnet restore
cd ../web && npm ci
```

`dotnet restore` reads the lock files; `npm ci` installs exactly what `package-lock.json` records.

## Configuration

### 1. The API registration in Microsoft Entra ID

Register one application for the API, single tenant, with no platform and no secret:

1. Under **Expose an API**, set the Application ID URI to `api://<client-id>` and add a delegated
   scope named `Orders.Read`, consentable by admins and users.
2. In the manifest, set `requestedAccessTokenVersion` (under `api`) to `2`. The API accepts v2.0
   access tokens only: their issuer is `https://login.microsoftonline.com/<tenant-id>/v2.0` and
   their audience is the client ID.
3. Note the directory (tenant) ID, the client ID and the display name.

### 2. The function app's settings

| Setting | Value | Secret? |
| --- | --- | --- |
| `EntraApi__TenantId` | the directory (tenant) ID | no |
| `EntraApi__ClientId` | the API registration's client ID | no |
| `EntraApi__RequiredScope` | `Orders.Read` | no |
| `EntraApi__Instance` | optional; `https://login.microsoftonline.com/` by default | no |
| `AzureWebJobsStorage__accountName`, `__credential`, `__clientId` | host storage through the managed identity | no |

The app starts only if these are valid: a missing or malformed tenant or client ID stops it at
startup with a message that names the setting, never its value. For a local run, copy
`api/src/Contoso.Orders/local.settings.sample.json` to `local.settings.json` (it is ignored by
git) and fill it in.

### 3. The web part

- In `web/config/package-solution.json`, replace `REPLACE-WITH-YOUR-API-DISPLAY-NAME` with the
  display name of the API registration. The scope is `Orders.Read`.
- In the property pane: **API base URL** is the function app's address, for example
  `https://contoso-orders.azurewebsites.net`; **API resource** is the Application ID URI
  (`api://<client-id>`) or the client ID. A URL with a query string, and above all one with
  `code=`, is refused: a web part's settings are readable by everyone who can open the page.

### 4. Approving the permission request

After the package is deployed to the app catalog, an administrator approves the `Orders.Read`
request on the **API access** page of the SharePoint admin center (an Application Administrator
can approve it for an API of your own). The grant is to SharePoint's principal for the whole
tenant, not to this package.

## Build

```bash
cd api && dotnet build -warnaserror
cd ../web && npm run build
```

`npm run build` compiles, lints, runs the SPFx build in production mode and writes
`web/sharepoint/solution/spfx-azure-functions.sppkg`.

## Run

### The API on your machine

```bash
cd api
scripts/local-check.sh <directory-tenant-id>
```

It starts the API under the local Functions host on `127.0.0.1:7171` (pass another port as the
second argument), with the settings as environment variables and local CORS for
`https://contoso.sharepoint.com`, then checks seven answers: 401 without a token, a function key
in the query changing nothing, 401 `invalid_token` for a token signed with a key Microsoft Entra ID
never published (in the body as well as the header), the CORS header on that refusal, a preflight
allowed for the SharePoint origin and refused for another, and `/admin` answering without the
master key, because the local host checks no keys. It needs no sign-in: the API reads the tenant's
public OpenID metadata. It stops the host when it ends.

To run the host yourself: `cd api/src/Contoso.Orders && func start` with a `local.settings.json`.

### The web part on a SharePoint page

`npm start` in `web` serves the bundle locally for a page in your tenant; `config/serve.json`
names the page. The token request and the call need a deployed API, an approved permission and
CORS for your SharePoint origin.

## Test

```bash
cd api && dotnet test -warnaserror     # 68 tests
cd ../web && npm test                  # 39 tests
```

The API's tests sign tokens with RSA keys of their own and serve them as the issuer's metadata,
so every validation rule runs against real JWTs without a tenant. The web part's tests drive the
orders client through fake transports: each status, body and failure the Function, App Service
authentication or the browser can produce.

## Deploy

Deployment was **not executed**. What follows is the documented path.

1. Compile the template and read what it creates:

   ```bash
   az bicep build --file infra/main.bicep --stdout > main.json
   ```

   A Flex Consumption app on Linux with the `dotnet-isolated` 10 runtime, a user-assigned
   identity, host storage with shared key access disabled, Application Insights with local
   authentication disabled, platform CORS for one SharePoint origin, basic publishing credentials
   disabled, TLS 1.2 as the minimum, the runtime's `/admin` endpoints isolated, and the role
   assignments below. App Service authentication is optional
   (`enableAppServiceAuthentication`); the code validates every token either way.
2. Deploy it with the tool your organization uses for Bicep, passing `apiClientId` and
   `sharePointOrigin`, then publish the API with `func azure functionapp publish <app-name>` or a
   pipeline.
3. Upload `web/sharepoint/solution/spfx-azure-functions.sppkg` to the app catalog and approve the
   permission request.

| Role | Scope | Why |
| --- | --- | --- |
| Storage Blob Data Owner | storage account | host storage, the function keys and the deployment package |
| Storage Table Data Contributor | storage account | the host's diagnostic events |
| Monitoring Metrics Publisher | Application Insights | telemetry with Microsoft Entra authentication |

## Limitations

- **SharePoint runtime validation: not executed.** The web part was compiled, built and packaged.
  It was not loaded on a SharePoint page, no token was requested and no permission was approved.
- **Nothing was deployed.** The template compiles with no warnings; whether it deploys cleanly in a
  given subscription and region was not tested.
- The local run proves how the API refuses calls; it never saw a token Microsoft Entra ID signed,
  so the path that serves orders was exercised by the unit tests only.
- `functionsRuntimeAdminIsolationEnabled` is documented as not settable on Linux in the
  Consumption plan. Whether Flex Consumption honours it was not established; the Bicep type
  definitions do not list it yet, hence the suppressed warning.
- Whether App Service authentication with `Return401` answers a CORS preflight before it requires
  a token was not established. If it refuses the preflight, the browser reports a CORS failure.
- Which `appid` or `azp` value tokens requested through SharePoint carry was not established, so
  the template sets no `allowedApplications` list.
- `AadHttpClient` 1.24.2 sends a request a second time, with a fresh token, when the first answer
  is 403; the published package code shows it. A refusal for a missing scope is therefore two
  calls.
- The demonstration store answers for any caller with a valid token. Replace it with your own.

### Dependency audit

On 19 December 2026:

- `dotnet list package --vulnerable --include-transitive`: no vulnerable packages in either
  project.
- `npm audit --omit=dev` in `web`: **0 vulnerabilities** in the packages the web part ships with.
- `npm audit` in `web`: **43** findings, all in development dependencies (1 critical, 4 high, 38
  moderate). The critical and high ones are one chain, `websocket-driver` through `sockjs` and
  `webpack-dev-server`, used by `@rushstack/heft-webpack5-plugin` for the local development
  server of `npm start`. The fixes npm offers replace SPFx packages with older major versions,
  which do not match SPFx 1.24.2, so none was applied. Run the development server only on a
  machine and network you trust.

## References

- [Azure Functions HTTP trigger](https://learn.microsoft.com/azure/azure-functions/functions-bindings-http-webhook-trigger)
- [Work with access keys in Azure Functions](https://learn.microsoft.com/azure/azure-functions/function-keys-how-to)
- [Securing Azure Functions](https://learn.microsoft.com/azure/azure-functions/security-concepts)
- [App settings reference for Azure Functions](https://learn.microsoft.com/azure/azure-functions/functions-app-settings)
- [Configure your App Service or Azure Functions app to use Microsoft Entra sign-in](https://learn.microsoft.com/azure/app-service/configure-authentication-provider-aad)
- [Microsoft identity platform access tokens](https://learn.microsoft.com/entra/identity-platform/access-tokens)
- [Secure applications and APIs by validating claims](https://learn.microsoft.com/entra/identity-platform/claims-validation)
- [Connect to Microsoft Entra ID-secured APIs in SPFx](https://learn.microsoft.com/sharepoint/dev/spfx/use-aadhttpclient)
- [Manage access to Microsoft Entra ID-secured APIs](https://learn.microsoft.com/sharepoint/api-access)
- [Azure Functions Flex Consumption plan hosting](https://learn.microsoft.com/azure/azure-functions/flex-consumption-plan)
- [RFC 6750, Bearer Token Usage](https://www.rfc-editor.org/rfc/rfc6750)
- [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)

## Licence

MIT. See `LICENSE`.
