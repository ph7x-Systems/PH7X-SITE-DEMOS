using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Contoso.Orders.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Contoso.Orders.Tests;

/// <summary>
/// A local stand-in for Microsoft Entra ID: an RSA key that signs tokens shaped like v2.0 access tokens.
/// It is not Microsoft Entra ID and has never issued a real token.
/// </summary>
internal static class Entra
{
    public const string TenantId = "72f988bf-0000-4000-8000-000000000001";
    public const string ClientId = "6e1c3a52-0000-4000-8000-000000000002";
    public const string UserObjectId = "0c5f1a7e-0000-4000-8000-000000000003";
    public const string OtherUserObjectId = "9a2b4c6d-0000-4000-8000-000000000004";
    public const string Scope = "Orders.Read";
    public static readonly string Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    public static RsaSecurityKey NewKey(string keyId) => new(RSA.Create(2048)) { KeyId = keyId };

    public static EntraApiOptions Options() => new() { TenantId = TenantId, ClientId = ClientId, RequiredScope = Scope };

    /// <summary>The claims of a delegated v2.0 access token for the API, which a test then changes.</summary>
    public static Dictionary<string, object> Claims(string objectId = UserObjectId) => new()
    {
        ["tid"] = TenantId,
        ["oid"] = objectId,
        ["scp"] = Scope,
        ["name"] = "Test User",
        ["ver"] = "2.0",
    };

    public static string Token(
        SecurityKey key,
        Action<Dictionary<string, object>>? change = null,
        string? issuer = null,
        string? audience = null,
        DateTime? notBefore = null,
        DateTime? expires = null,
        string algorithm = SecurityAlgorithms.RsaSha256)
    {
        var claims = Claims();
        change?.Invoke(claims);
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? Issuer,
            Audience = audience ?? ClientId,
            Claims = claims,
            IssuedAt = (notBefore ?? now).AddMinutes(-1),
            NotBefore = notBefore ?? now.AddMinutes(-1),
            Expires = expires ?? now.AddHours(1),
            SigningCredentials = new SigningCredentials(key, algorithm),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>A token with no signature at all: its header says alg "none".</summary>
    public static string Unsigned()
    {
        var handler = new JsonWebTokenHandler();
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = ClientId,
            Claims = Claims(),
            Expires = DateTime.UtcNow.AddHours(1),
        });
    }
}

/// <summary>The issuer's metadata as the validator reads it: the published keys, and what a refresh reads.</summary>
internal sealed class FakeMetadata(params SecurityKey[] published) : IConfigurationManager<OpenIdConnectConfiguration>
{
    private SecurityKey[] current = published;

    /// <summary>The keys the next refresh reads, as when Microsoft Entra ID has rotated its keys.</summary>
    public SecurityKey[]? AfterRefresh { get; set; }

    public int Refreshes { get; private set; }

    /// <summary>What reading the metadata throws, as when Microsoft Entra ID cannot be reached.</summary>
    public Exception? Failure { get; set; }

    public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        var configuration = new OpenIdConnectConfiguration { Issuer = Entra.Issuer };
        foreach (var key in current)
        {
            configuration.SigningKeys.Add(key);
        }

        return Task.FromResult(configuration);
    }

    public void RequestRefresh()
    {
        Refreshes++;
        if (AfterRefresh is not null)
        {
            current = AfterRefresh;
        }
    }
}

internal sealed class Harness
{
    public RsaSecurityKey Key { get; } = Entra.NewKey("key-1");
    public FakeMetadata Metadata { get; }
    public FakeLogger<BearerTokenValidator> Log { get; } = new();
    public BearerTokenValidator Validator { get; }

    public Harness(EntraApiOptions? options = null)
    {
        Metadata = new FakeMetadata(Key);
        Validator = new BearerTokenValidator(Metadata, Microsoft.Extensions.Options.Options.Create(options ?? Entra.Options()), Log);
    }

    public string Token(Action<Dictionary<string, object>>? change = null) => Entra.Token(Key, change);
}

internal static class Http
{
    public static HttpRequest Get(params string[] authorization)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/orders";
        if (authorization.Length > 0)
        {
            context.Request.Headers.Authorization = authorization;
        }

        return context.Request;
    }

    public static async Task<Executed> ExecuteAsync(IActionResult result)
    {
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;
        await result.ExecuteResultAsync(new ActionContext(context, new RouteData(), new ActionDescriptor()));
        var text = Encoding.UTF8.GetString(body.ToArray());
        return new Executed(context.Response.StatusCode, context.Response.ContentType, context.Response.Headers,
            JsonNode.Parse(text)!.AsObject());
    }
}

internal sealed record Executed(int Status, string? ContentType, IHeaderDictionary Headers, JsonObject Body);
