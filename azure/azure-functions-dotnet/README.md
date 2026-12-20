# Export intake on Azure Functions with .NET 10: the example

A small Azure Functions app on the .NET 10 isolated worker that takes a request over HTTP,
promises nothing it has not stored, and does the work once per request however many times the
message arrives. An HTTP function validates the request, answers with RFC 9457 problem details
when it refuses one, records an idempotency key in Table storage and enqueues the work. A
queue-triggered function claims the key, does the work under a timeout, and either records the
result or leaves the message to the runtime's retries and poison queue.

It accompanies the article *Azure Functions with .NET 10: What Production Requires*. The article
quotes this code by region (`#region name` ... `#endregion`); every quoted block is the region as
it stands here.

The tests run with `dotnet test` and need no Azure subscription, no storage emulator and no
network. The domain is invented (Contoso statement exports); nothing here comes from a real
system.

## Prerequisites

- The .NET 10 SDK. `global.json` asks for 10.0.100 and rolls forward to the latest installed
  feature band, so any 10.0 SDK from 10.0.100 on builds it.
- Nothing else for the build and the tests.
- To run it locally (optional, not part of the tests):
  - Azure Functions Core Tools 4.x (`func`);
  - Azurite, the storage emulator, for example through `npx azurite`.
- To compile the template (optional): the Azure CLI with Bicep (`az bicep build`).

## Versions

| Package | Version | Used by |
| --- | --- | --- |
| Azure.Functions.Sdk (MSBuild project SDK) | 1.1.0 | the function app |
| Microsoft.Azure.Functions.Worker | 2.52.0 | the function app |
| Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore | 2.1.1 | the function app |
| Microsoft.Azure.Functions.Worker.Extensions.Storage.Queues | 5.5.6 | the function app |
| Microsoft.Azure.Functions.Worker.OpenTelemetry | 1.2.0 | the function app |
| OpenTelemetry.Extensions.Hosting | 1.21.0 | the function app |
| Azure.Monitor.OpenTelemetry.Exporter | 1.10.0 | the function app |
| Azure.Storage.Queues | 12.28.2 | the function app |
| Azure.Data.Tables | 12.13.0 | the function app |
| Azure.Identity | 1.21.0 | the function app |
| Microsoft.NET.Test.Sdk | 18.13.0 | the tests |
| xunit | 2.9.3 | the tests |
| xunit.runner.visualstudio | 4.0.2 | the tests |
| Microsoft.Extensions.Diagnostics.Testing | 11.1.0 | the tests |
| Microsoft.Extensions.TimeProvider.Testing | 11.1.0 | the tests |

These were the current stable versions on nuget.org on 10 December 2026. Versions are set once,
in `Directory.Packages.props` (central package management); the SDK version is set in
`global.json`. Every project commits its `packages.lock.json`, which also pins the transitive
packages.

All projects target `net10.0`, with nullable reference types, implicit usings and warnings as
errors (`Directory.Build.props`).

## Project layout

```text
ExportIntake.slnx
Directory.Build.props        net10.0, nullable, warnings as errors, lock files
Directory.Packages.props     every package version, once
Directory.Solution.targets   the AZFW0108 remediation for solution restores
src/Contoso.Intake/
  Program.cs                 host builder, options, telemetry
  host.json                  queue retries, poison, timeouts, telemetry mode
  local.settings.sample.json the local settings, with no secret in them
  Requests/                  the HTTP functions, validation, Idempotency-Key, payload hash
  Processing/                the queue-triggered function and the processor
  Idempotency/               the record per key in Table storage
  Messaging/                 the work message and the queue sender
  Configuration/             options, their validators, the storage clients
  Http/                      problem details and JSON results
tests/Contoso.Intake.Tests/  xUnit tests, no Azure, no emulator
infra/main.bicep             Flex Consumption, user-assigned identity, role assignments
scripts/local-run.sh         a local run against Azurite (optional)
```

## Install

```bash
dotnet restore ExportIntake.slnx --locked-mode
```

`--locked-mode` restores exactly what the lock files name and fails if a project file asks for
anything else. A continuous integration build that sets `ContinuousIntegrationBuild=true` gets
locked mode automatically.

Restoring the solution does not run the post-restore hook of `Azure.Functions.Sdk` that
generates the extension project, which raises warning AZFW0108. `Directory.Solution.targets` is
the remediation Microsoft documents for that warning; restoring `src/Contoso.Intake` on its own
needs nothing.

## Configuration

Copy the sample to the file the Functions host reads, which `.gitignore` excludes:

```bash
cp src/Contoso.Intake/local.settings.sample.json src/Contoso.Intake/local.settings.json
```

| Setting | Meaning | Default |
| --- | --- | --- |
| `IntakeStorage` | `UseDevelopmentStorage=true`, for the local emulator only | none |
| `IntakeStorage__queueServiceUri` | queue endpoint for an identity-based connection | none |
| `IntakeStorage__tableServiceUri` | table endpoint for an identity-based connection | none |
| `IntakeStorage__credential` | `managedidentity` in Azure; omit locally to use your own sign-in | none |
| `IntakeStorage__clientId` | client ID of the user-assigned identity | none |
| `Intake__MaxBodyBytes` | largest accepted body, 1024 to 1048576 | 16384 |
| `Intake__CreateMissingResources` | create the queues and the table on first use (emulator only) | false |
| `Processing__ProcessingTimeout` | how long one attempt at the work may run | 00:02:00 |
| `Processing__ClaimLease` | how long a claim holds; at least one minute above the timeout | 00:06:00 |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | export telemetry to Application Insights when set | none |
| `Telemetry__ManagedIdentityClientId` | identity the worker's exporter authenticates with | none |

Every setting is validated when the host starts. A wrong value stops the app with a message
that names the setting and never repeats its value. A connection string is accepted only for the
emulator: in Azure the app uses the service URIs and a managed identity, and the template
disables shared key access on the storage account.

`host.json` holds what the host reads: `telemetryMode` (`OpenTelemetry`), `functionTimeout`
(five minutes), and the queue settings (`maxDequeueCount` 5, `visibilityTimeout` 30 seconds,
`batchSize` 8, `newBatchThreshold` 4, `messageEncoding` base64). Keep `Processing__ClaimLease`
longer than `functionTimeout`, so that no claim expires while the invocation holding it is still
allowed to run.

## Build

```bash
dotnet build ExportIntake.slnx -warnaserror
```

## Run

```bash
cp src/Contoso.Intake/local.settings.sample.json src/Contoso.Intake/local.settings.json
npx azurite --silent --location .azurite --inMemoryPersistence &
cd src/Contoso.Intake && func start
```

Then, from another terminal:

```bash
curl -i http://localhost:7071/api/exports \
  -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: "5c1f2a9e-7b3d-4e8a-9f60-2d4b8c7e1a35"' \
  -d '{"accountId":"ACC-000123","format":"csv","from":"2026-11-01","to":"2026-11-30"}'
curl -i http://localhost:7071/api/exports/5c1f2a9e-7b3d-4e8a-9f60-2d4b8c7e1a35
```

The first call answers `202 Accepted` with a `Location`; the second reports the state. Locally
the host does not check function keys. `scripts/local-run.sh` does all of this in one go and
stops what it started.

`UseDevelopmentStorage=true` names the emulator's default ports, 10000 to 10002, so Azurite must
listen on them. The script refuses to start if those ports, or the host's port 7071, are already
in use, so it never writes into an emulator that something else on the machine is running.

## Test

```bash
dotnet test ExportIntake.slnx -warnaserror
```

118 tests, in these classes:

| Test class | What it proves |
| --- | --- |
| `SubmissionValidatorTests` | malformed JSON, repeated property names, missing and wrong fields, date ranges, unknown properties with escaped pointers |
| `IdempotencyKeyTests` | the header as a quoted Structured Field string, length and characters, parameters and repeated headers refused |
| `WorkMessageTests` | the queue message round trip, versions, unknown members, a request changed after hashing, the hash ignores layout |
| `ProblemResultTests` | `application/problem+json`, the standard members, the `errors` extension, `Retry-After`, the trace identifier |
| `IntakeFunctionTests` | 415, 400, 413, 422, 503 and 202 through the real function, retries with the same key, a key reused with another body |
| `TableIdempotencyStoreTests` | insert-once, conditional claims, leases, a race between two deliveries, a lost claim, release, the missing table |
| `RequestProcessorTests` | work done once, duplicates and copies in flight skipped, transient failure released and rethrown, timeout, host shutdown, permanent failure, log scopes |
| `ProcessorFunctionTests` | a message that cannot succeed is parked at once, a transient failure escapes to the runtime |
| `OptionsTests` | each option validator, startup validation through `IStartupValidator`, credentials, base64 encoding, the telemetry switch |
| `StorageRequestQueueTests` | parked messages never expire, a missing queue is created only when allowed |

`FakeTableClient` and `FakeQueueClient` (in `TestDoubles.cs`) subclass the Azure SDK clients and
keep the service's concurrency rules in memory: an insert of an existing row fails with 409, and
an update with a stale ETag fails with 412. They prove the code's handling of those answers, not
the service's behaviour.

## Deploy

Deployment was **not executed**. What follows is the documented path.

1. Compile the template and read what it creates:

   ```bash
   az bicep build --file infra/main.bicep --stdout > main.json
   ```

   It creates a Flex Consumption plan and app on Linux with the `dotnet-isolated` 10 runtime, a
   user-assigned identity, a storage account with shared key access disabled, the two queues and
   the table, Application Insights with local authentication disabled, and the role assignments
   listed below.
2. Deploy it to a resource group with the tool your organisation uses for Bicep, and publish the
   app with `func azure functionapp publish <app-name>` or a pipeline. Flex Consumption deploys a
   package to a blob container and has no deployment slots.
3. Role assignments can take several minutes to apply; until they do, calls from the app are
   refused with 403.

| Role | Scope | Why |
| --- | --- | --- |
| Storage Blob Data Owner | storage account | host storage and the deployment package |
| Storage Table Data Contributor | storage account | the idempotency table and the host's diagnostic events |
| Storage Queue Data Reader | `export-requests` | the queue trigger |
| Storage Queue Data Message Processor | `export-requests` | the queue trigger |
| Storage Queue Data Message Sender | `export-requests` | the intake function |
| Storage Queue Data Contributor | `export-requests-poison` | the runtime's poison move and the processor's parking |
| Monitoring Metrics Publisher | Application Insights | host and worker telemetry with Microsoft Entra authentication |

## Limitations

- The local run (`scripts/local-run.sh`, with Core Tools and Azurite) was not executed for the
  article: on the machine that built it, the emulator's default ports were held by other work, and
  the script stopped at its port check as designed. The build and the tests were run.
- Nothing was deployed. The template compiles; whether it deploys cleanly in a given
  subscription and region, and whether every role is sufficient, was not tested.
- Whether the queue trigger's identity needs more than Storage Queue Data Contributor on the
  poison queue when the runtime moves a message there is not established. The template grants
  Contributor on that queue alone.
- The function key is the only check on callers. It identifies nothing about the caller; put
  Microsoft Entra authentication or API Management in front before real use.
- The status endpoint answers for any key it is given. Keys should be random (a UUID), as the
  Idempotency-Key draft recommends, so that they cannot be guessed.
- The work itself is a stand-in (`ExportJobHandler`). Whatever replaces it must be safe to run
  more than once: the claim makes a second run unlikely, not impossible.
- Records in the table are never deleted. A retention policy is yours to decide.
- The Idempotency-Key header field is an Internet-Draft (draft-ietf-httpapi-idempotency-key-header-09),
  not an RFC; its details may still change.

## References

Checked on 10 December 2026.

- [Guide for running C# Azure Functions in the isolated worker model](https://learn.microsoft.com/azure/azure-functions/dotnet-isolated-process-guide)
- [AZFW0108: restoring a solution does not generate the extension project](https://learn.microsoft.com/azure/azure-functions/errors-diagnostics/msbuild-sdk-rules/azfw0108)
- [Azure Queue storage trigger for Azure Functions](https://learn.microsoft.com/azure/azure-functions/functions-bindings-storage-queue-trigger)
- [Azure Queue storage bindings: host.json settings](https://learn.microsoft.com/azure/azure-functions/functions-bindings-storage-queue#host-json)
- [Configure connections to remote services in Azure Functions](https://learn.microsoft.com/azure/azure-functions/manage-connections)
- [Azure Functions Flex Consumption plan hosting](https://learn.microsoft.com/azure/azure-functions/flex-consumption-plan)
- [Use OpenTelemetry with Azure Functions](https://learn.microsoft.com/azure/azure-functions/opentelemetry-howto)
- [Work with access keys in Azure Functions](https://learn.microsoft.com/azure/azure-functions/function-keys-how-to)
- [Designing Azure Functions for identical input](https://learn.microsoft.com/azure/azure-functions/functions-idempotent)
- [Azure built-in roles for Storage](https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/storage)
- [Understanding the Table service data model](https://learn.microsoft.com/rest/api/storageservices/understanding-the-table-service-data-model)
- [Put Message](https://learn.microsoft.com/rest/api/storageservices/put-message)
- [RFC 9457: Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- [RFC 9110: HTTP Semantics](https://www.rfc-editor.org/rfc/rfc9110)
- [RFC 9651: Structured Field Values for HTTP](https://www.rfc-editor.org/rfc/rfc9651)
- [The Idempotency-Key HTTP Header Field, draft 09](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/)

## Licence

MIT. See `LICENSE`.
