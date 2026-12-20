using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.Intake.Http;

/// <summary>A JSON response with an optional <c>Location</c>, written without the MVC formatters.</summary>
public sealed class JsonBodyResult(int status, JsonObject body, string? location = null) : IActionResult
{
    public int Status { get; } = status;
    public JsonObject Body { get; } = body;
    public string? Location { get; } = location;

    public async Task ExecuteResultAsync(ActionContext context)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = Status;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        if (Location is not null)
        {
            response.Headers.Location = Location;
        }

        await response.WriteAsync(Body.ToJsonString(), context.HttpContext.RequestAborted);
    }
}
