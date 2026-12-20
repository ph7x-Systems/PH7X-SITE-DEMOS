using Contoso.Orders.Auth;
using Contoso.Orders.Orders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Contoso.Orders.Hosting;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddOrdersApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EntraApiOptions>()
            .Bind(configuration.GetSection(EntraApiOptions.Section))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EntraApiOptions>, EntraApiOptionsValidator>();

        #region metadata
        // One metadata cache per process. It reads the issuer's OpenID Connect document and signing
        // keys over HTTPS, keeps them, and reads them again on its own schedule or when asked.
        services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(provider =>
        {
            var entra = provider.GetRequiredService<IOptions<EntraApiOptions>>().Value;
            return new ConfigurationManager<OpenIdConnectConfiguration>(
                entra.MetadataAddress,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = true });
        });
        #endregion

        services.AddSingleton<BearerTokenValidator>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IOrderStore, DemoOrderStore>();
        return services;
    }
}
