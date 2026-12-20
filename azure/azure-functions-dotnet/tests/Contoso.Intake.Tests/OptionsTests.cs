using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using Azure.Storage.Queues;
using Contoso.Intake.Configuration;
using Contoso.Intake.Hosting;
using Contoso.Intake.Messaging;
using Contoso.Intake.Processing;
using Contoso.Intake.Requests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Contoso.Intake.Tests;

public sealed class OptionsTests
{
    private const string ClientId = "00000000-0000-0000-0000-00000000c0de";

    private static ValidateOptionsResult Storage(StorageOptions options) =>
        new StorageOptionsValidator().Validate(null, options);

    private static IConfiguration Configuration(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, (string?)s.Value)))
            .Build();

    private static ServiceProvider Services(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddIntake(configuration);
        return services.BuildServiceProvider();
    }

    [Theory]
    [InlineData(1023, false)]
    [InlineData(1024, true)]
    [InlineData(1048576, true)]
    [InlineData(1048577, false)]
    public void The_body_limit_has_a_floor_and_a_ceiling(int bytes, bool valid) =>
        Assert.Equal(valid, new IntakeOptionsValidator().Validate(null, new IntakeOptions { MaxBodyBytes = bytes }).Succeeded);

    [Fact]
    public void The_default_processing_settings_are_valid() =>
        Assert.True(new ProcessingOptionsValidator().Validate(null, new ProcessingOptions()).Succeeded);

    [Fact]
    public void A_lease_that_could_expire_during_the_work_is_refused()
    {
        var result = new ProcessingOptionsValidator().Validate(null, new ProcessingOptions
        {
            ProcessingTimeout = TimeSpan.FromMinutes(5),
            ClaimLease = TimeSpan.FromMinutes(5.5),
        });

        Assert.Contains("ClaimLease", result.FailureMessage);
    }

    [Fact]
    public void A_zero_timeout_is_refused() =>
        Assert.False(new ProcessingOptionsValidator().Validate(null, new ProcessingOptions { ProcessingTimeout = TimeSpan.Zero }).Succeeded);

    [Theory]
    [InlineData("UseDevelopmentStorage=true")]
    [InlineData("UseDevelopmentStorage=true;")]
    public void The_emulator_connection_string_is_accepted(string value) =>
        Assert.True(Storage(new StorageOptions { ConnectionString = value }).Succeeded);

    [Fact]
    public void Any_other_connection_string_is_refused() =>
        Assert.Contains("only for the local emulator",
            Storage(new StorageOptions { ConnectionString = "DefaultEndpointsProtocol=https;AccountName=contoso" }).FailureMessage);

    [Fact]
    public void An_identity_based_connection_is_accepted() =>
        Assert.True(Storage(new StorageOptions
        {
            QueueServiceUri = "https://contoso.queue.core.windows.net",
            TableServiceUri = "https://contoso.table.core.windows.net",
            Credential = "managedidentity",
            ClientId = ClientId,
        }).Succeeded);

    [Fact]
    public void Both_forms_at_once_are_refused() =>
        Assert.Contains("one form only", Storage(new StorageOptions
        {
            ConnectionString = "UseDevelopmentStorage=true",
            QueueServiceUri = "https://contoso.queue.core.windows.net",
        }).FailureMessage);

    [Fact]
    public void No_connection_at_all_is_refused() =>
        Assert.Contains("not configured", Storage(new StorageOptions()).FailureMessage);

    [Fact]
    public void Service_uris_must_be_https()
    {
        var result = Storage(new StorageOptions
        {
            QueueServiceUri = "http://contoso.queue.core.windows.net",
            TableServiceUri = "https://contoso.table.core.windows.net",
        });

        Assert.Contains("IntakeStorage__queueServiceUri", result.FailureMessage);
        Assert.DoesNotContain("tableServiceUri must", result.FailureMessage);
    }

    [Fact]
    public void Only_managed_identity_is_accepted_as_a_credential() =>
        Assert.Contains("credential", Storage(new StorageOptions
        {
            QueueServiceUri = "https://contoso.queue.core.windows.net",
            TableServiceUri = "https://contoso.table.core.windows.net",
            Credential = "clientsecret",
        }).FailureMessage);

    [Fact]
    public void A_client_id_needs_managed_identity_and_is_never_echoed()
    {
        var result = Storage(new StorageOptions
        {
            QueueServiceUri = "https://contoso.queue.core.windows.net",
            TableServiceUri = "https://contoso.table.core.windows.net",
            ClientId = "not-a-guid-value",
        });

        Assert.Contains("requires IntakeStorage__credential", result.FailureMessage);
        Assert.Contains("GUID", result.FailureMessage);
        Assert.DoesNotContain("not-a-guid-value", result.FailureMessage);
    }

    [Fact]
    public void A_wrong_setting_stops_the_host_at_startup_naming_the_setting()
    {
        using var provider = Services(Configuration(
            ("IntakeStorage", "UseDevelopmentStorage=true"),
            ("Processing:ProcessingTimeout", "00:05:00"),
            ("Processing:ClaimLease", "00:05:00")));

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains("Processing:ClaimLease", error.Message);
    }

    [Fact]
    public void A_complete_local_configuration_starts_and_resolves_every_function()
    {
        using var provider = Services(Configuration(("IntakeStorage", "UseDevelopmentStorage=true")));

        provider.GetRequiredService<IStartupValidator>().Validate();

        Assert.NotNull(ActivatorUtilities.CreateInstance<IntakeFunction>(provider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<ProcessorFunction>(provider));
    }

    [Fact]
    public void Managed_identity_settings_build_a_managed_identity_credential() =>
        Assert.IsType<ManagedIdentityCredential>(StorageClients.CreateCredential(
            new StorageOptions { Credential = "ManagedIdentity", ClientId = ClientId }));

    [Fact]
    public void Without_managed_identity_the_developer_sign_in_is_used() =>
        Assert.IsType<DefaultAzureCredential>(StorageClients.CreateCredential(new StorageOptions()));

    [Fact]
    public void Queue_clients_encode_messages_as_base64_like_the_trigger_expects() =>
        Assert.Equal(QueueMessageEncoding.Base64, StorageClients.QueueOptions().MessageEncoding);

    [Fact]
    public void Telemetry_is_exported_only_when_a_connection_string_is_set()
    {
        Assert.False(TelemetrySettings.ExportsToAzureMonitor(Configuration()));
        Assert.True(TelemetrySettings.ExportsToAzureMonitor(Configuration(
            (TelemetrySettings.ConnectionStringKey, "InstrumentationKey=placeholder"))));
    }

    [Fact]
    public void The_exporter_authenticates_with_the_identity_when_a_client_id_is_set()
    {
        var withIdentity = new AzureMonitorExporterOptions();
        var without = new AzureMonitorExporterOptions();

        TelemetrySettings.Configure(Configuration((TelemetrySettings.ClientIdKey, ClientId)), withIdentity);
        TelemetrySettings.Configure(Configuration(), without);

        Assert.IsType<ManagedIdentityCredential>(withIdentity.Credential);
        Assert.Null(without.Credential);
    }
}
