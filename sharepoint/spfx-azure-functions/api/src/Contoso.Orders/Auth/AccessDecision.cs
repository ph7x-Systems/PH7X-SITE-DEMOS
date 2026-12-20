namespace Contoso.Orders.Auth;

/// <summary>The caller a validated token establishes, keyed by its object ID, never by a name or an email.</summary>
public sealed record Caller(string ObjectId, string TenantId, string? DisplayName);

/// <summary>What the API decided about one request's credentials.</summary>
public abstract record AccessDecision
{
    private AccessDecision()
    {
    }

    /// <summary>The token is valid and carries the scope.</summary>
    public sealed record Allowed(Caller Caller) : AccessDecision;

    /// <summary>No token at all: 401 with a bare challenge (RFC 6750, section 3.1).</summary>
    public sealed record NoToken : AccessDecision;

    /// <summary>A token that is not valid for this API: 401 invalid_token. The reason is for the log.</summary>
    public sealed record InvalidToken(string Reason) : AccessDecision;

    /// <summary>A valid token without the scope this API needs: 403 insufficient_scope.</summary>
    public sealed record InsufficientScope(string Reason) : AccessDecision;

    /// <summary>The issuer's signing keys could not be read, so no token can be checked: 503, not a challenge.</summary>
    public sealed record Unavailable : AccessDecision;
}
