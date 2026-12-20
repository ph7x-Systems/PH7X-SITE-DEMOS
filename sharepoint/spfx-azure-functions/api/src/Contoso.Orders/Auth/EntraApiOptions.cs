namespace Contoso.Orders.Auth;

#region entra-options
/// <summary>
/// The API's own registration in Microsoft Entra ID. None of these values is a secret: the API
/// validates tokens with the issuer's public keys, so it holds no client secret at all.
/// </summary>
public sealed class EntraApiOptions
{
    public const string Section = "EntraApi";

    /// <summary>The Microsoft Entra cloud. Change it only for a national cloud.</summary>
    public string Instance { get; set; } = "https://login.microsoftonline.com/";

    /// <summary>The directory (tenant) ID of the organization the API serves.</summary>
    public string TenantId { get; set; } = "";

    /// <summary>The application (client) ID of the API's registration: the audience of a v2.0 token.</summary>
    public string ClientId { get; set; } = "";

    /// <summary>The delegated scope every call needs, as the registration exposes it.</summary>
    public string RequiredScope { get; set; } = "Orders.Read";

    /// <summary>Tolerance for clocks that disagree, applied to exp and nbf.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The v2.0 issuer. The registration asks for v2.0 tokens (requestedAccessTokenVersion 2).</summary>
    public string Issuer => $"{Instance.TrimEnd('/')}/{TenantId.Trim().ToLowerInvariant()}/v2.0";

    /// <summary>Where the issuer publishes its OpenID Connect metadata, signing keys included.</summary>
    public string MetadataAddress => $"{Issuer}/.well-known/openid-configuration";
}
#endregion
