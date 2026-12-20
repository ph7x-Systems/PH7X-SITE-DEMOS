using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Contoso.Orders.Auth;

/// <summary>
/// Validates the bearer token SharePoint obtained for the web part, with Microsoft's JWT library and the
/// signing keys Microsoft Entra ID publishes, then decides what the caller may do.
/// </summary>
public sealed partial class BearerTokenValidator(
    IConfigurationManager<OpenIdConnectConfiguration> metadata,
    IOptions<EntraApiOptions> options,
    ILogger<BearerTokenValidator> logger)
{
    private const string Scheme = "Bearer ";

    private readonly EntraApiOptions settings = options.Value;

    // MapInboundClaims off: claims keep their JWT names (tid, oid, scp), not the long SOAP-era URIs.
    private readonly JsonWebTokenHandler handler = new() { MapInboundClaims = false };

    #region validate-token
    public async Task<AccessDecision> ValidateAsync(StringValues authorization, CancellationToken cancellationToken)
    {
        if (StringValues.IsNullOrEmpty(authorization) || string.IsNullOrWhiteSpace(authorization.ToString()))
        {
            return new AccessDecision.NoToken();
        }

        if (authorization.Count > 1)
        {
            return Invalid("the request has more than one Authorization header");
        }

        // RFC 6750: the scheme is case-insensitive and the token follows it.
        var header = authorization.ToString();
        if (!header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) || header.Length == Scheme.Length)
        {
            return Invalid("the Authorization header is not a bearer token");
        }

        var token = header[Scheme.Length..].Trim();
        TokenValidationResult result;
        try
        {
            result = await ValidateSignedTokenAsync(token, cancellationToken);

            // Microsoft Entra ID rotates its signing keys. A token signed with a key this process has not
            // read yet is the one failure that reading the metadata again can change.
            if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                metadata.RequestRefresh();
                result = await ValidateSignedTokenAsync(token, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // No metadata has ever been read: Entra ID is unreachable, or the tenant setting is wrong.
            // That is the API's failure, not the caller's, so it is not answered as a refused token.
            LogMetadataUnavailable(logger, exception);
            return new AccessDecision.Unavailable();
        }

        return result.IsValid ? Authorize(result.ClaimsIdentity) : Invalid(Describe(result.Exception));
    }
    #endregion

    #region validation-parameters
    private async Task<TokenValidationResult> ValidateSignedTokenAsync(string token, CancellationToken cancellationToken)
    {
        var configuration = await metadata.GetConfigurationAsync(cancellationToken);
        var parameters = new TokenValidationParameters
        {
            // The issuer's published keys. The API holds no secret: it only verifies signatures.
            IssuerSigningKeys = configuration.SigningKeys,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            // RS256 only: never "none", never a symmetric algorithm keyed with a public key.
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidIssuer = settings.Issuer,
            // A v2.0 access token names the API by its client ID.
            ValidAudience = settings.ClientId,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = settings.ClockSkew,
        };
        return await handler.ValidateTokenAsync(token, parameters);
    }
    #endregion

    #region authorize-claims
    private AccessDecision Authorize(ClaimsIdentity identity)
    {
        // The issuer already names the tenant. Microsoft's guidance is to check tid as well.
        var tenant = identity.FindFirst("tid")?.Value;
        if (!string.Equals(tenant, settings.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("the token belongs to another tenant");
        }

        // The caller is its object ID, stable and unique in the tenant. Never an email or a UPN.
        var objectId = identity.FindFirst("oid")?.Value;
        if (!Guid.TryParse(objectId, out _))
        {
            return Invalid("the token carries no object ID");
        }

        // A delegated token carries scp. A token without it was issued to an application acting
        // as itself, which this API does not serve.
        var scopes = identity.FindFirst("scp")?.Value;
        if (string.IsNullOrEmpty(scopes))
        {
            return Forbidden("the token is not a delegated token");
        }

        var granted = scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!granted.Contains(settings.RequiredScope, StringComparer.Ordinal))
        {
            return Forbidden($"the token does not carry {settings.RequiredScope}");
        }

        return new AccessDecision.Allowed(new Caller(objectId!, tenant!, identity.FindFirst("name")?.Value));
    }
    #endregion

    // The log says which check failed. The response does not: a caller learns that the token was
    // refused, not how close it came. Neither ever carries the token.
    private AccessDecision.InvalidToken Invalid(string reason)
    {
        LogRefused(logger, 401, reason);
        return new AccessDecision.InvalidToken(reason);
    }

    private AccessDecision.InsufficientScope Forbidden(string reason)
    {
        LogRefused(logger, 403, reason);
        return new AccessDecision.InsufficientScope(reason);
    }

    private static string Describe(Exception? exception) => exception switch
    {
        SecurityTokenExpiredException => "the token has expired",
        SecurityTokenNotYetValidException => "the token is not valid yet",
        SecurityTokenNoExpirationException => "the token has no expiry",
        SecurityTokenInvalidAudienceException => "the token was issued for another audience",
        SecurityTokenInvalidIssuerException => "the token was issued by another issuer",
        SecurityTokenSignatureKeyNotFoundException => "the signing key is not in the issuer's metadata",
        SecurityTokenInvalidAlgorithmException => "the signing algorithm is not accepted",
        SecurityTokenInvalidSignatureException => "the signature does not verify",
        SecurityTokenMalformedException => "the token is not a well-formed JWT",
        null => "the token is not valid",
        _ => $"the token is not valid ({exception.GetType().Name})",
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Refused a call with {Status}: {Reason}.")]
    private static partial void LogRefused(ILogger logger, int status, string reason);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Could not read the token issuer's metadata; calls are answered 503 until it can be read.")]
    private static partial void LogMetadataUnavailable(ILogger logger, Exception exception);
}
