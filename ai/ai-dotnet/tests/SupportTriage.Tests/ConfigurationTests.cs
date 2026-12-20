using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using SupportTriage.Ai;

namespace SupportTriage.Tests;

public sealed class ConfigurationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private static readonly IConfiguration NothingCommitted = Config();

    [Fact]
    public void With_nothing_configured_the_app_runs_offline()
    {
        var settings = ModelSettings.Load(Config(), NothingCommitted);

        Assert.Equal(ModelProvider.Offline, settings.Provider);
        Assert.IsType<OfflineChatClient>(ModelClients.Create(settings));
    }

    #region test-key-in-committed-file
    [Fact]
    public void A_key_in_the_committed_settings_file_stops_the_app()
    {
        var committed = Config(("Model:ApiKey", "simulated-key"));

        var error = Assert.Throws<InvalidOperationException>(() => ModelSettings.Load(committed, committed));

        Assert.Contains("appsettings.json", error.Message);
        Assert.DoesNotContain("simulated-key", error.Message);
    }
    #endregion

    [Fact]
    public void A_key_from_user_secrets_or_the_environment_is_accepted_for_OpenAI()
    {
        var settings = ModelSettings.Load(
            Config(("Model:Provider", "OpenAI"), ("Model:Model", "simulated-model"), ("Model:ApiKey", "simulated-key")),
            NothingCommitted);

        Assert.Equal(ModelProvider.OpenAI, settings.Provider);
        Assert.Equal("simulated-key", settings.ApiKey);
    }

    [Fact]
    public void OpenAI_without_a_key_stops_the_app()
    {
        Assert.Throws<InvalidOperationException>(() => ModelSettings.Load(
            Config(("Model:Provider", "OpenAI"), ("Model:Model", "simulated-model")), NothingCommitted));
    }

    [Fact]
    public void Azure_OpenAI_refuses_a_key_and_uses_Entra_ID_only()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ModelSettings.Load(
            Config(("Model:Provider", "AzureOpenAI"), ("Model:Model", "triage"),
                ("Model:Endpoint", "https://resource.example.org/"), ("Model:ApiKey", "simulated-key")),
            NothingCommitted));

        Assert.Contains("Entra ID", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://resource.example.org/")]
    [InlineData("https://<your-resource>.openai.azure.com/")]
    [InlineData("resource.example.org")]
    public void Azure_OpenAI_needs_a_real_https_endpoint(string? endpoint)
    {
        Assert.Throws<InvalidOperationException>(() => ModelSettings.Load(
            Config(("Model:Provider", "AzureOpenAI"), ("Model:Model", "triage"), ("Model:Endpoint", endpoint)),
            NothingCommitted));
    }

    [Fact]
    public void An_unknown_provider_stops_the_app()
    {
        Assert.Throws<InvalidOperationException>(() => ModelSettings.Load(Config(("Model:Provider", "Other")), NothingCommitted));
    }

    [Fact]
    public void Printing_the_settings_never_prints_the_key()
    {
        var settings = new ModelSettings(ModelProvider.OpenAI, "simulated-model", null, "simulated-secret-value");

        Assert.DoesNotContain("simulated-secret-value", settings.ToString());
        Assert.Contains("key set", settings.ToString());
    }

    [Fact]
    public void Token_prices_turn_usage_into_an_estimate_and_nothing_into_nothing()
    {
        var prices = new TokenPrices(InputPerMillion: 1.00m, OutputPerMillion: 4.00m, Currency: "EUR");

        Assert.Equal(3.00m, prices.Estimate(new UsageDetails { InputTokenCount = 1_000_000, OutputTokenCount = 500_000 }));
        Assert.Null(prices.Estimate(new UsageDetails { InputTokenCount = 10 }));
        Assert.Null(prices.Estimate(null));
    }
}
