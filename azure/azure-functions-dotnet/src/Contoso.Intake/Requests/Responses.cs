using System.Text.Json.Nodes;
using Contoso.Intake.Http;
using Contoso.Intake.Idempotency;
using Microsoft.AspNetCore.Http;

namespace Contoso.Intake.Requests;

internal static class Responses
{
    /// <summary>202 with a Location that points at the status of the request (RFC 9110, 15.3.3).</summary>
    public static JsonBodyResult Accepted(HttpRequest request, RequestRecord record) =>
        new(StatusCodes.Status202Accepted, Describe(record),
            request.PathBase + request.Path + "/" + Uri.EscapeDataString(record.Key));

    public static JsonBodyResult Status(RequestRecord record) =>
        new(StatusCodes.Status200OK, Describe(record));

    // What a caller may see. LastError stays in storage and telemetry.
    private static JsonObject Describe(RequestRecord record) => new()
    {
        ["idempotencyKey"] = record.Key,
        ["state"] = record.State.ToString().ToLowerInvariant(),
        ["acceptedAt"] = record.AcceptedAt,
        ["completedAt"] = record.CompletedAt,
        ["attempts"] = record.Attempts,
        ["summary"] = record.Summary,
    };
}
