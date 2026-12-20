using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.Configuration;

namespace Contoso.Intake.Hosting;

/// <summary>
/// When and how the worker exports telemetry to Application Insights. Without a connection
/// string nothing is exported, so a local run needs no Azure resource.
/// </summary>
public static class TelemetrySettings
{
    public const string ConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>App setting <c>Telemetry__ManagedIdentityClientId</c>.</summary>
    public const string ClientIdKey = "Telemetry:ManagedIdentityClientId";

    public static bool ExportsToAzureMonitor(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration[ConnectionStringKey]);

    public static void Configure(IConfiguration configuration, AzureMonitorExporterOptions exporter)
    {
        // With local authentication disabled on the Application Insights resource, the worker
        // authenticates with the app's user-assigned identity. The host is configured separately
        // through APPLICATIONINSIGHTS_AUTHENTICATION_STRING.
        var clientId = configuration[ClientIdKey];
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            exporter.Credential = new ManagedIdentityCredential(
                ManagedIdentityId.FromUserAssignedClientId(clientId));
        }
    }
}
