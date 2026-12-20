using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.Intake.Http;

/// <summary>An RFC 9457 problem details response, written without the MVC formatters.</summary>
public sealed class ProblemResult(int status, string type, string title, string detail) : IActionResult
{
    public const string MediaType = "application/problem+json";

    public int Status { get; } = status;
    public string Type { get; } = type;
    public string Title { get; } = title;
    public string Detail { get; } = detail;

    /// <summary>Extension members, written beside the standard ones.</summary>
    public JsonObject Extensions { get; } = [];

    /// <summary>When set, sent as <c>Retry-After</c> in seconds.</summary>
    public TimeSpan? RetryAfter { get; init; }

    #region problem-details
    public async Task ExecuteResultAsync(ActionContext context)
    {
        var body = new JsonObject
        {
            ["type"] = Type,
            ["title"] = Title,
            ["status"] = Status,
            ["detail"] = Detail,
        };
        foreach (var (name, value) in Extensions)
        {
            body[name] = value?.DeepClone();
        }

        // The trace identifier lets a caller's report be matched to the telemetry of the call.
        if (Activity.Current is { } activity)
        {
            body["traceId"] = activity.TraceId.ToString();
        }

        var response = context.HttpContext.Response;
        response.StatusCode = Status;
        response.ContentType = MediaType;
        response.Headers.ContentLanguage = "en";
        response.Headers.CacheControl = "no-store";
        if (RetryAfter is { } delay)
        {
            response.Headers.RetryAfter =
                ((int)Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        await response.WriteAsync(body.ToJsonString(), context.HttpContext.RequestAborted);
    }
    #endregion
}
