# Connecting SPFx to external REST APIs: the example

A SharePoint Framework 1.24.2 web part for **SharePoint Online** that reads items from an external REST API
through a small service layer, and a local demonstration API that answers with every case the service layer
has to handle. It accompanies the article *Connecting SPFx to External REST APIs* on ph7x.com.

The web part can read from four kinds of API, chosen in its property pane:

| Source | SPFx client | Authentication |
| --- | --- | --- |
| Public API | `HttpClient` | none; no cookies are sent |
| API protected by Microsoft Entra ID | `AadHttpClient` | a token for one resource, obtained by SharePoint |
| Microsoft Graph | `MSGraphClientV3` | a token for Microsoft Graph, obtained by SharePoint |
| SharePoint REST on the current web | `SPHttpClient` | the user's SharePoint session |

Whatever the client, the same service layer (`src/services`) applies a timeout, honours cancellation, retries
only what is safe to repeat, validates the JSON it receives, follows next links only on the same origin and
turns every failure into one typed error, including RFC 9457 problem details.

This project targets SharePoint Online only. SPFx 1.24.2 is not supported on SharePoint Server Subscription
Edition, which supports SPFx v1.0 to v1.5 according to the compatibility reference read on 10 December 2026.

## Prerequisites

- Node.js 22, 24 or 26 (the range in `package.json`, which the SPFx 1.24.2 generator wrote). Microsoft
  recommends Node.js 26 LTS for a new SPFx 1.24 environment; this example was built and tested on 22.23.5.
- npm, as shipped with Node.js.
- To deploy: a SharePoint Online tenant where you may upload to the tenant App Catalog, and an administrator
  who can approve API access requests. Nothing in the build or the tests needs a tenant.
- For the Entra-protected source: an API registered in Microsoft Entra ID that exposes a delegated scope.

## Versions

| Component | Version | Where it is set |
| --- | --- | --- |
| SharePoint Framework | 1.24.2 | `package.json`, `.yo-rc.json` |
| Generator | `@microsoft/generator-sharepoint` 1.24.2 | used once, to scaffold |
| Node.js used for the build and tests | 22.23.5 | your machine |
| TypeScript | ~5.8.0 (5.8.3 installed) | `package.json` |
| React and React DOM | 18.3.1 | `package.json` |
| Fluent UI React | ^8.106.4 (8.125.11 installed) | `package.json` |
| Toolchain | Heft 1.3.2 with `@microsoft/spfx-web-build-rig` 1.24.2 | `package.json` |
| Types for the tests | `@types/node` 22.20.8 | `package.json` |
| Test runner | `node:test`, built into Node.js | `package.json` scripts |

`package-lock.json` pins every installed version.

## Install

```bash
npm ci
```

`npm ci` installs exactly what `package-lock.json` records. Use `npm install` only when you mean to change a
dependency.

## Configuration

### Web part properties

| Property | Default | Meaning |
| --- | --- | --- |
| `source` | `public` | `public`, `entra`, `graph` or `sharepoint` |
| `apiBaseUrl` | `https://api.example.org` | Base URL of your API, for `public` and `entra` |
| `apiResource` | `api://00000000-0000-0000-0000-000000000000` | Application ID URI or client ID of the API registration, for `entra` |
| `pageSize` | 5 | 1 to 50 |
| `timeoutSeconds` | 10 | 1 to 60, per attempt |

The property pane refuses a base URL with a query string or credentials in it. Anything typed into a web part
property is stored with the page and readable by everyone who can open the page, so a function key, an API
Management subscription key or any other secret must never be put there. Use a token-based design instead.

### API permission requests

`config/package-solution.json` declares the delegated permissions the solution asks for:

```json
"webApiPermissionRequests": [
  { "resource": "REPLACE-WITH-YOUR-API-DISPLAY-NAME", "scope": "Items.Read" },
  { "resource": "Microsoft Graph", "scope": "Sites.Read.All" }
]
```

Replace the first `resource` with the **display name** of your API's registration in Microsoft Entra ID, and
`Items.Read` with the scope it exposes. Delete the entry you do not use. The `apiResource` web part property
must name the same application (its Application ID URI or client ID).

### Local debugging page

`config/serve.json` points at `https://{tenantDomain}/sites/dev/SitePages/Development.aspx`. Set the
`SPFX_SERVE_TENANT_DOMAIN` environment variable or edit the URL to use a page you can edit. The SharePoint
Online workbench was retired on 1 December 2026; web parts are debugged on real pages.

### Demonstration API

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | 7071 | Port to listen on, on 127.0.0.1 |
| `ALLOWED_ORIGIN` | `https://contoso.sharepoint.com` | The one origin CORS allows |

## Build

```bash
npm run build      # heft test --clean --production, then heft package-solution --production
npm run package    # heft package-solution --production, again, on its own
```

The solution package is written to `sharepoint/solution/spfx-external-apis.sppkg`.

## Run

### The demonstration API

```bash
npm run demo-api
```

It listens on `http://127.0.0.1:7071`, prints `curl` commands and a token valid for ten minutes, and serves:

| Path | Answer |
| --- | --- |
| `/api/items?pageSize=N&page=P` | 200, twelve items in pages, with an absolute `nextLink` |
| `/api/items?pageSize=0` | 400, `application/problem+json` with an `errors` member |
| `/api/protected/items` | 401 with `WWW-Authenticate`, 403 for a token without the scope, 200 with a valid token |
| `/api/status/{400,403,404,409,429,500,502,503,504}` | that status as problem details; `?retryAfter=S` adds `Retry-After` |
| `/api/flaky?key=K&failures=F&status=S` | fails F times for key K, then answers 200 |
| `/api/slow?delayMs=MS` | answers after the delay, at most 30 seconds |
| `/api/invalid-json`, `/api/wrong-shape`, `/api/sign-in-page` | a broken body, valid JSON of the wrong shape, HTML with a 200 |
| `/api/foreign-next-link` | a page whose `nextLink` points to another origin |
| anything else | 404 problem details |

The token check in `demo-api/jwt.mjs` verifies an RS256 signature against a key set generated when the process
starts, then the audience, issuer, expiry, not-before and `scp`. It is a local stand-in written to make those
checks visible. It is not Microsoft Entra ID, it never sees an Entra token, and a real API should validate
tokens with a maintained library or its platform's middleware.

### The web part on a SharePoint page

```bash
npm start
```

`heft start` builds, serves the bundle over HTTPS from your machine and opens the page in `config/serve.json`;
append the debug query string it prints to load the local manifest. A SharePoint page is served over HTTPS, so
the API it calls must be reachable over HTTPS from the browser and must allow the SharePoint origin in CORS.
Loading this web part on a SharePoint page was not done for this example.

## Tests

```bash
npm test                    # compiles the tests with tsconfig.test.json, then runs all of them
npm run test:unit           # tests/unit only
npm run test:integration    # tests/integration only
```

- **Unit tests** (`tests/unit`, 64 tests) run the service layer against simulated transports defined in
  `tests/support/fakes.ts`. No network is involved.
- **Integration tests** (`tests/integration`, 33 tests) start the demonstration API on a free port of
  127.0.0.1 and call it over real HTTP with the platform's `fetch`, through the same service layer. Tokens are
  signed with a key pair created for each run. The CORS tests read the headers with `node:http`, because only a
  browser enforces CORS.
- The SPFx adapters in `src/adapters/spfxTransports.ts` and the web part class need SharePoint to run. They
  are covered by TypeScript compilation and the SPFx project build only.

The tests are compiled to `temp/test-build` and are not part of the SPFx bundle. For the same reason
`eslint.config.js` leaves `tests/` out of the SPFx lint, whose type-aware rules read `tsconfig.json`; the
tests are checked by the TypeScript compiler in strict mode instead.

## Deploy

1. Run `npm run build`. Check that `sharepoint/solution/spfx-external-apis.sppkg` exists.
2. Upload the `.sppkg` to the tenant App Catalog (SharePoint admin center, **More features**, **Apps**) and
   deploy it. `skipFeatureDeployment` is `true`, so the web part can be made available to all sites.
3. The upload creates the permission requests declared in `webApiPermissionRequests`. An administrator
   approves or rejects them on the **API access** page of the SharePoint admin center, or with
   `Get-SPOTenantServicePrincipalPermissionRequests` and
   `Approve-SPOTenantServicePrincipalPermissionRequest -RequestId <guid>` in the SharePoint Online Management
   Shell. Approval of Microsoft Graph or another Microsoft API needs a Global Administrator; a third-party API
   registered in the tenant needs an Application Administrator.
4. Approved delegated permissions are granted to the *SharePoint Online Client Extensibility Web Application
   Principal* and apply to the whole tenant, not only to this solution. Removing the solution does not revoke
   them; revoke with `Revoke-SPOTenantServicePrincipalPermission` when they are no longer needed.
5. Add the web part to a page, open its property pane and choose the source.

A rejected request does not stop the package from deploying. The web part then fails at run time with a 401 or
a token error, which it reports.

## Project structure

```text
config/                      SPFx configuration; package-solution.json holds the permission requests
demo-api/                    the demonstration API: server.mjs, jwt.mjs, start.mjs
src/adapters/                fetchTransport.ts and spfxTransports.ts: clients turned into one transport
src/services/                http, errors, retry, apiClient, items, validation, settings, describeError
src/webparts/externalApiDemo the web part, its React component and an error boundary
tests/unit/                  unit tests, simulated transports
tests/integration/           integration tests, real HTTP against the demonstration API
tests/support/               fakes, token signing, starting the demonstration API
tsconfig.test.json           compiles the tests for Node.js, separately from the SPFx build
```

## Limitations

- **SharePoint runtime validation: not executed.** The web part was compiled, built and packaged; it was not
  loaded on a SharePoint page, no token was requested from Microsoft Entra ID and no permission was approved.
- The SPFx adapters are not unit tested. Their behaviour inside SharePoint was read from the SPFx 1.24.2
  type declarations and published package code, not observed at run time.
- Whether `MSGraphClientV3` forwards the `signal` option to `fetch` was not observed. The service layer
  abandons the call on timeout or cancellation either way.
- `AadHttpClient` in SPFx 1.24.2 repeats a request once with a fresh token when the response is 403, as its
  published package code shows. That behaviour is not documented and may change.
- The demonstration API validates tokens it signed itself. It says nothing about the tokens Microsoft Entra ID
  issues for a real API, which a real API must validate against the tenant's published keys.
- The `sharepoint` source asks for `application/json;odata.metadata=none`; which spelling of the next link
  SharePoint returns with that header was not observed, so both are accepted.
- Not compatible with SharePoint Server Subscription Edition.
- `npm audit` reports findings in the SPFx build toolchain; see below.

### Dependency audit

`npm audit` on 10 December 2026, against `package-lock.json`:

- `npm audit --omit=dev`: **0 vulnerabilities** in the packages the web part ships with.
- `npm audit`: **43** findings, all in development dependencies (1 critical, 4 high, 38 moderate). The
  critical and high ones are one chain: `websocket-driver` 0.7.5 through `sockjs` and `webpack-dev-server`
  5.2.7, which `@rushstack/heft-webpack5-plugin` uses for the local development server of `npm start`. The
  moderate ones are in Jest, typescript-eslint, `minimatch`, `glob` and the CSS minifier chain (`cssnano`,
  `svgo`, `css-select`, `css-what`).
- The fixes npm offers replace SPFx packages with older major versions (1.22.2, 1.20.1 and 1.16.1), which do
  not match SPFx 1.24.2, so none was applied. Run the development server only on a machine and network you
  trust, and run `npm audit` again after each SPFx release.

## References

- [SharePoint Framework v1.24.2 release notes](https://learn.microsoft.com/sharepoint/dev/spfx/release-1.24.2)
- [SPFx compatibility reference](https://learn.microsoft.com/sharepoint/dev/spfx/compatibility)
- [Connect to Microsoft Entra ID-secured APIs in SPFx](https://learn.microsoft.com/sharepoint/dev/spfx/use-aadhttpclient)
- [Manage access to Microsoft Entra ID-secured APIs](https://learn.microsoft.com/sharepoint/api-access)
- [Use MSGraphClientV3](https://learn.microsoft.com/sharepoint/dev/spfx/use-msgraph)
- [Connect to anonymous APIs](https://learn.microsoft.com/sharepoint/dev/spfx/connect-to-anonymous-apis)
- [Connect to SharePoint APIs](https://learn.microsoft.com/sharepoint/dev/spfx/connect-to-sharepoint)
- [SharePoint Framework debug toolbar](https://learn.microsoft.com/sharepoint/dev/spfx/debug-toolbar)
- [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- [RFC 6750, Bearer Token Usage](https://www.rfc-editor.org/rfc/rfc6750)
- [RFC 9110, HTTP Semantics](https://www.rfc-editor.org/rfc/rfc9110)

## Licence

MIT. See `LICENSE`.
