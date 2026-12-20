using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.Orders.Http;

/// <summary>An RFC 9457 problem details response, written without the MVC formatters.</summary>
public sealed class ProblemResult(int status, string title, string detail) : IActionResult
{
    public const string MediaType = "application/problem+json";

    public int Status { get; } = status;
    public string Title { get; } = title;
    public string Detail { get; } = detail;

    /// <summary>When set, sent as <c>WWW-Authenticate</c> (RFC 6750).</summary>
    public string? Challenge { get; init; }

    /// <summary>The RFC 6750 error code, repeated in the body where browser code can read it.</summary>
    public string? Error { get; init; }

    /// <summary>The scope a 403 asks for, repeated in the body for the same reason.</summary>
    public string? Scope { get; init; }

    public async Task ExecuteResultAsync(ActionContext context)
    {
        var body = new JsonObject
        {
            ["type"] = "about:blank",
            ["title"] = Title,
            ["status"] = Status,
            ["detail"] = Detail,
        };
        if (Error is not null)
        {
            body["error"] = Error;
        }

        if (Scope is not null)
        {
            body["scope"] = Scope;
        }

        var response = context.HttpContext.Response;
        response.StatusCode = Status;
        response.ContentType = MediaType;
        response.Headers.CacheControl = "no-store";
        if (Challenge is not null)
        {
            response.Headers.WWWAuthenticate = Challenge;
        }

        await response.WriteAsync(body.ToJsonString(), context.HttpContext.RequestAborted);
    }
}
