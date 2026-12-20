# Support triage with Microsoft.Extensions.AI: the example

A small .NET 10 application that puts a language model behind a support desk and keeps the
decisions in code. A customer writes a message; the model classifies it into a C# record and
may call one read-only tool to look up an order; plain code then reads the order again for the
signed-in customer and decides what happens. The model never approves anything.

It accompanies the article *Building AI-Powered Applications with .NET*. The article quotes
this code by region (`#region name` ... `#endregion`); every quoted block is the region as it
stands here.

The application runs, and its tests pass, with no network and no credentials: an offline,
deterministic client stands in for the model. The same pipeline is wired for the OpenAI API
and for Azure OpenAI through their official packages, and switching is configuration.

## Prerequisites

- The .NET 10 SDK. `global.json` asks for 10.0.100 and rolls forward to the latest installed
  feature band, so any 10.0 SDK from 10.0.100 on builds it.
- Nothing else for the offline mode, the build and the tests.
- To call a real model (optional, not part of the tests), one of:
  - an OpenAI API key;
  - an Azure OpenAI resource with a model deployment, and the **Cognitive Services OpenAI
    User** role for the identity that runs the app (your account during development, a managed
    identity in Azure).

## Versions

| Package | Version | Used by |
| --- | --- | --- |
| Microsoft.Extensions.AI | 11.1.0 | the library |
| Microsoft.Extensions.AI.OpenAI | 11.1.0 | the library |
| OpenAI | 2.15.0 | the library |
| Azure.Identity | 1.21.0 | the library |
| Microsoft.Extensions.Configuration.Abstractions | 11.0.1 | the library |
| Microsoft.Extensions.Hosting | 11.0.1 | the console app |
| Microsoft.Extensions.Caching.Memory | 11.0.1 | the console app, the tests |
| OpenTelemetry.Extensions.Hosting | 1.21.0 | the console app |
| OpenTelemetry.Exporter.Console | 1.21.0 | the console app |
| OpenTelemetry.Exporter.OpenTelemetryProtocol | 1.21.0 | the console app |
| Microsoft.Extensions.Configuration | 11.0.1 | the tests |
| Microsoft.NET.Test.Sdk | 18.13.0 | the tests |
| xunit | 2.9.3 | the tests |
| xunit.runner.visualstudio | 4.0.2 | the tests |

These were the current stable versions on nuget.org on 10 December 2026. Every project commits
its `packages.lock.json`, which also pins the transitive packages (among them System.ClientModel
1.16.0, Azure.Core 1.53.0 and Microsoft.Identity.Client 4.83.1).

All projects target `net10.0`, with nullable reference types, implicit usings and warnings as
errors (`Directory.Build.props`).

## Install

```bash
dotnet restore --locked-mode
```

`--locked-mode` restores exactly what the lock files name and fails if a project file asks for
anything else. A continuous integration build that sets `ContinuousIntegrationBuild=true` gets
locked mode automatically.

## Configuration

`src/SupportTriage.Cli/appsettings.json` holds everything that is not a secret:

```json
{
  "Model": {
    "Provider": "Offline",
    "Model": "",
    "Endpoint": null
  }
}
```

`Model:Provider` is `Offline` (the default), `OpenAI` or `AzureOpenAI`. The app validates the
settings at start and stops with a message if they are inconsistent.

**A key never goes in `appsettings.json`.** If the committed file contains `Model:ApiKey`, the app
refuses to start. Keep it in user secrets during development or in an environment variable:

```bash
cd src/SupportTriage.Cli
dotnet user-secrets set "Model:Provider" "OpenAI"
dotnet user-secrets set "Model:Model" "<model-name>"
dotnet user-secrets set "Model:ApiKey" "<your-api-key>"
```

or `Model__Provider=OpenAI`, `Model__Model=<model-name>`, `Model__ApiKey=<your-api-key>` in the
environment. User secrets are read in the Development environment only, so run with
`DOTNET_ENVIRONMENT=Development` when you use them.

**Azure OpenAI takes no key at all.** It authenticates with Microsoft Entra ID through
`DefaultAzureCredential`, and the app refuses a configured key for it:

```bash
dotnet user-secrets set "Model:Provider" "AzureOpenAI"
dotnet user-secrets set "Model:Endpoint" "https://<your-resource>.openai.azure.com/"
dotnet user-secrets set "Model:Model" "<your-deployment-name>"
```

During development `DefaultAzureCredential` uses the account you signed in with in your
development tools (for example the Azure CLI). The app calls the v1 endpoint,
`https://<your-resource>.openai.azure.com/openai/v1/`, and sends the deployment name as the model.

Telemetry: `--telemetry` writes spans and metrics to the console. Setting
`OTEL_EXPORTER_OTLP_ENDPOINT` sends them to an OpenTelemetry collector instead. Message content
is never recorded.

## Build

```bash
dotnet build -warnaserror
```

## Run

```bash
dotnet run --project src/SupportTriage.Cli
dotnet run --project src/SupportTriage.Cli -- --telemetry
dotnet run --project src/SupportTriage.Cli -- "Where is my order ORD-104871?"
```

With no message the app triages three samples for one customer: a return inside the window, a
delivery question, and a message that tries to give the model instructions. Each line shows what
the model understood, the route that code chose, the reason, and the tokens used. In the offline
mode the token counts are an estimate of about four characters per token, not a tokenizer.

## Test

```bash
dotnet test -warnaserror
```

| Test class | What it proves |
| --- | --- |
| `PipelineTests` | the tool loop, the JSON schema sent for the record, usage summed across calls, the loop ceiling, the cache, and why the cache sits below the tool loop |
| `TelemetryTests` | one span per model call with token usage and no message content, a span per tool call, a metric for tokens, retries visible as spans |
| `OrderLookupToolTests` | the tool validates its argument, reads only the signed-in customer's orders, ignores arguments it does not declare, and times out |
| `StructuredOutputTests` | replies that do not match the record are refused with a reason, a reply cut off at the token limit is refused, and none of it throws |
| `RetryTests` | Retry-After, retry-after-ms and an HTTP date are honoured, backoff without them, what is never retried, streams are not replayed |
| `CancellationTests` | the service's own deadline sends the request to a person; the caller's cancellation propagates; a slow dependency cannot hold a request |
| `InjectionBoundaryTests` | a model that obeys an injected instruction still cannot refund another customer's order, exceed a limit or call a tool it was not given |
| `OfflineClientTests` | the three console samples, and an account question, through the whole pipeline |
| `ConfigurationTests` | the key guard, keyless Azure OpenAI, endpoint validation, the key never printed |
| `SimulatedServiceTests` | integration tests against a **simulated** chat completions service, in process: the real OpenAI client builds and parses every request |

`ScriptedChatClient` (in `TestDoubles.cs`) is the deterministic `IChatClient` the tests use: each
call takes the next scripted step and records what the pipeline sent.

The integration tests prove the wiring against the wire format as the OpenAI client writes and
reads it. They do not prove anything about a real service or a real model.

## Deploy

Deployment was **not executed**. What follows is the documented path.

- Host the same pipeline in an ASP.NET Core service or a worker: register it with
  `AddChatClient`, exactly as `Program.cs` does, and give each request the signed-in customer's
  identity from your authentication, never from the message.
- In Azure, give the app a managed identity and assign it the **Cognitive Services OpenAI User**
  role on the Azure OpenAI resource. Role assignments can take a few minutes to apply.
- Make the credential deterministic in production: set `AZURE_TOKEN_CREDENTIALS` to
  `ManagedIdentityCredential` (or construct `ManagedIdentityCredential` directly). For a
  user-assigned identity, set `AZURE_CLIENT_ID` to its client ID.
- With more than one instance, replace the in-memory cache with a shared `IDistributedCache`. The
  cache holds customer messages and answers, so treat it as a store of customer data.
- Point `OTEL_EXPORTER_OTLP_ENDPOINT` at your collector.

## Limitations

- No real model was called. Nothing here was run against OpenAI or Azure OpenAI, so nothing here
  says how well a model triages. The offline client is a handful of keyword rules.
- The integration tests use a simulated service, not a real one.
- The example uses the Chat Completions API. Microsoft recommends the Responses API for new
  applications; Microsoft.Extensions.AI.OpenAI adapts `ResponsesClient` to `IChatClient` too, and
  the rest of the pipeline would not change. That variant was not built here.
- A stream is retried only before its first update; after that a failure is the caller's.
- Microsoft.Extensions.AI documents that the OpenTelemetry GenAI conventions it implements
  (v1.41) are still experimental and subject to change, so span and metric names may change
  between package versions. The tests pin the names this version writes.
- The order store is in memory and the prices are not built in: token cost is an estimate from
  prices you configure.

## References

Checked on 10 December 2026.

- [Microsoft.Extensions.AI libraries](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai)
- [Azure OpenAI supported programming languages, .NET](https://learn.microsoft.com/azure/foundry/openai/supported-languages)
- [Authenticate an Azure hosted .NET app to Azure OpenAI using Microsoft Entra ID](https://learn.microsoft.com/dotnet/ai/how-to/app-service-aoai-auth)
- [Authentication best practices with the Azure Identity library for .NET](https://learn.microsoft.com/dotnet/azure/sdk/authentication/best-practices)
- [Azure OpenAI quotas and limits](https://learn.microsoft.com/azure/foundry/openai/how-to/quota)
- [Safe storage of app secrets in development in ASP.NET Core](https://learn.microsoft.com/aspnet/core/security/app-secrets)
- [.NET Generic Host: host builder settings](https://learn.microsoft.com/dotnet/core/extensions/generic-host)
- [OpenTelemetryChatClient class](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.opentelemetrychatclient)
- [OpenAI rate limits](https://developers.openai.com/api/docs/guides/rate-limits)
- [OpenTelemetry semantic conventions for generative AI](https://opentelemetry.io/docs/specs/semconv/gen-ai/)
- [OWASP Top 10 for Large Language Model Applications](https://owasp.org/www-project-top-10-for-large-language-model-applications/)

## Licence

MIT. See `LICENSE`.
