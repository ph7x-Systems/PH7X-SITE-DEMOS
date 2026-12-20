using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.Orders.Http;

/// <summary>A JSON response that no cache keeps, written without the MVC formatters.</summary>
public sealed class JsonBodyResult(int status, JsonObject body) : IActionResult
{
    public int Status { get; } = status;
    public JsonObject Body { get; } = body;

    public async Task ExecuteResultAsync(ActionContext context)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = Status;
        response.ContentType = "application/json; charset=utf-8";
        // A user's data, read with that user's token: no shared cache may keep it.
        response.Headers.CacheControl = "no-store";
        await response.WriteAsync(Body.ToJsonString(), context.HttpContext.RequestAborted);
    }
}
