using Azure.Monitor.OpenTelemetry.Exporter;
using Contoso.Intake.Hosting;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;

#region program
var builder = FunctionsApplication.CreateBuilder(args);

// ASP.NET Core integration: functions take HttpRequest and return IActionResult.
builder.ConfigureFunctionsWebApplication();

// Options validated when the host starts, the storage clients and the services.
builder.Services.AddIntake(builder.Configuration);

// Telemetry from the worker process. The host process is configured in host.json.
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeScopes = true;
    logging.IncludeFormattedMessage = true;
});

var telemetry = builder.Services.AddOpenTelemetry().UseFunctionsWorkerDefaults();
if (TelemetrySettings.ExportsToAzureMonitor(builder.Configuration))
{
    telemetry.UseAzureMonitorExporter(exporter =>
        TelemetrySettings.Configure(builder.Configuration, exporter));
}

builder.Build().Run();
#endregion
