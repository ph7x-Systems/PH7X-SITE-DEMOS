using Contoso.Orders.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.Orders.Http;

/// <summary>The response to a request whose credentials were refused, as RFC 6750 separates them.</summary>
public static class Challenge
{
    #region challenge
    public static IActionResult For(AccessDecision decision, string requiredScope) => decision switch
    {
        // No credentials at all: a bare challenge, without an error code (RFC 6750, section 3.1).
        AccessDecision.NoToken => new ProblemResult(401, "Unauthorized", "The request has no access token.")
        {
            Challenge = "Bearer",
        },
        // The reason stays in the log. The caller learns that the token was refused, not which check failed.
        AccessDecision.InvalidToken => new ProblemResult(401, "Unauthorized", "The access token is not valid for this API.")
        {
            Challenge = "Bearer error=\"invalid_token\"",
            Error = "invalid_token",
        },
        AccessDecision.InsufficientScope => new ProblemResult(403, "Forbidden", $"The access token does not carry the {requiredScope} scope.")
        {
            Challenge = $"Bearer error=\"insufficient_scope\", scope=\"{requiredScope}\"",
            Error = "insufficient_scope",
            Scope = requiredScope,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(decision), "Only a refusal has a challenge."),
    };
    #endregion
}
