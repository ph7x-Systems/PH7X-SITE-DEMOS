using System.Text.Json.Nodes;
using Contoso.Intake.Requests;

namespace Contoso.Intake.Http;

/// <summary>Every problem this API answers with, in one place.</summary>
public static class Problems
{
    /// <summary>
    /// Placeholder base for the problem type URIs. RFC 9457 asks that a type URI identify the
    /// problem; point these at your own documentation.
    /// </summary>
    public const string TypeBase = "https://example.com/problems/";

    public static ProblemResult UnsupportedMediaType() => new(415, TypeBase + "unsupported-media-type",
        "Unsupported media type", "Send the body as application/json.");

    public static ProblemResult MissingIdempotencyKey() => new(400, TypeBase + "idempotency-key-missing",
        "Idempotency-Key is missing",
        "This operation requires an Idempotency-Key header whose value is a quoted string.");

    public static ProblemResult InvalidIdempotencyKey(string detail) => new(400, TypeBase + "idempotency-key-invalid",
        "Idempotency-Key is not valid", detail);

    public static ProblemResult PayloadTooLarge(int limit) => new(413, TypeBase + "payload-too-large",
        "Request body too large", $"The body may be at most {limit} bytes.");

    public static ProblemResult MalformedJson() => new(400, TypeBase + "malformed-json",
        "Body is not valid JSON", "The body is not one JSON value, or it repeats a property name.");

    public static ProblemResult Validation(IReadOnlyList<FieldError> errors)
    {
        var problem = new ProblemResult(422, TypeBase + "validation",
            "The request is not valid", "One or more fields failed validation. See errors.");
        var list = new JsonArray();
        foreach (var error in errors)
        {
            list.Add(new JsonObject { ["detail"] = error.Detail, ["pointer"] = error.Pointer });
        }

        problem.Extensions["errors"] = list;
        return problem;
    }

    public static ProblemResult KeyReused() => new(422, TypeBase + "idempotency-key-reused",
        "Idempotency-Key is already used",
        "This key was sent before with a different body. A different request needs a new key.");

    public static ProblemResult Unavailable(TimeSpan retryAfter) => new(503, TypeBase + "temporarily-unavailable",
        "Temporarily unavailable",
        "The request was not accepted. Retry it with the same Idempotency-Key.")
    {
        RetryAfter = retryAfter,
    };

    public static ProblemResult NotFound() => new(404, TypeBase + "not-found",
        "Not found", "No export request has this key.");
}
