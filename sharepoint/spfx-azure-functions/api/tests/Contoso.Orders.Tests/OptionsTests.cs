using Contoso.Orders.Auth;
using Contoso.Orders.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Contoso.Orders.Tests;

public sealed class OptionsTests
{
    private static ValidateOptionsResult Validate(Action<EntraApiOptions> change)
    {
        var options = Entra.Options();
        change(options);
        return new EntraApiOptionsValidator().Validate(null, options);
    }

    [Fact]
    public void A_complete_registration_is_accepted() =>
        Assert.True(Validate(_ => { }).Succeeded);

    [Theory]
    [InlineData("")]
    [InlineData("common")]
    [InlineData("organizations")]
    [InlineData("contoso.onmicrosoft.com")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("REPLACE-WITH-YOUR-DIRECTORY-TENANT-ID")]
    public void The_tenant_must_be_one_directory_id(string tenant)
    {
        var result = Validate(options => options.TenantId = tenant);

        Assert.True(result.Failed);
        Assert.Contains("EntraApi__TenantId", result.FailureMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("api://6e1c3a52-0000-4000-8000-000000000002")]
    [InlineData("REPLACE-WITH-THE-API-APPLICATION-CLIENT-ID")]
    public void The_client_id_must_be_the_application_id(string clientId)
    {
        var result = Validate(options => options.ClientId = clientId);

        Assert.True(result.Failed);
        Assert.Contains("EntraApi__ClientId", result.FailureMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Orders.Read Orders.Write")]
    [InlineData("api://6e1c3a52-0000-4000-8000-000000000002/Orders.Read")]
    public void The_scope_is_one_scope_name(string scope) =>
        Assert.True(Validate(options => options.RequiredScope = scope).Failed);

    [Theory]
    [InlineData("http://login.microsoftonline.com/")]
    [InlineData("login.microsoftonline.com")]
    public void The_instance_must_be_https(string instance) =>
        Assert.True(Validate(options => options.Instance = instance).Failed);

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void The_clock_skew_is_at_most_five_minutes(int minutes) =>
        Assert.True(Validate(options => options.ClockSkew = TimeSpan.FromMinutes(minutes)).Failed);

    [Fact]
    public void A_failure_names_the_setting_and_never_repeats_its_value()
    {
        var result = Validate(options => options.TenantId = "contoso.onmicrosoft.com");

        Assert.DoesNotContain("contoso.onmicrosoft.com", result.FailureMessage);
    }

    [Fact]
    public void The_issuer_and_metadata_address_are_the_v2_endpoints_of_the_tenant()
    {
        var options = Entra.Options();

        Assert.Equal($"https://login.microsoftonline.com/{Entra.TenantId}/v2.0", options.Issuer);
        Assert.Equal($"https://login.microsoftonline.com/{Entra.TenantId}/v2.0/.well-known/openid-configuration",
            options.MetadataAddress);
    }

    [Fact]
    public void The_host_refuses_to_start_with_a_placeholder_left_in_the_settings()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EntraApi:TenantId"] = "REPLACE-WITH-YOUR-DIRECTORY-TENANT-ID",
                ["EntraApi:ClientId"] = Entra.ClientId,
            })
            .Build();
        using var provider = new ServiceCollection().AddLogging().AddOrdersApi(configuration).BuildServiceProvider();

        var failure = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<EntraApiOptions>>().Value);
        Assert.Contains("EntraApi__TenantId", failure.Message);
    }

    [Fact]
    public void A_complete_configuration_registers_the_validator_and_one_metadata_cache()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EntraApi:TenantId"] = Entra.TenantId,
                ["EntraApi:ClientId"] = Entra.ClientId,
            })
            .Build();
        using var provider = new ServiceCollection().AddLogging().AddOrdersApi(configuration).BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<BearerTokenValidator>());
        Assert.Same(
            provider.GetRequiredService<IConfigurationManager<OpenIdConnectConfiguration>>(),
            provider.GetRequiredService<IConfigurationManager<OpenIdConnectConfiguration>>());
    }
}
