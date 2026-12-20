using System.Diagnostics;
using Contoso.Intake.Http;
using Contoso.Intake.Requests;

namespace Contoso.Intake.Tests;

public sealed class ProblemResultTests
{
    [Fact]
    public async Task A_problem_is_written_as_problem_json_with_the_standard_members()
    {
        var response = await Http.ExecuteAsync(Problems.MissingIdempotencyKey());

        Assert.Equal(400, response.Status);
        Assert.Equal("application/problem+json", response.ContentType);
        Assert.Equal(Problems.TypeBase + "idempotency-key-missing", (string?)response.Body["type"]);
        Assert.Equal("Idempotency-Key is missing", (string?)response.Body["title"]);
        Assert.Equal(400, (int?)response.Body["status"]);
        Assert.NotNull(response.Body["detail"]);
        Assert.Equal("no-store", response.Headers.CacheControl);
    }

    [Fact]
    public async Task Validation_errors_travel_as_an_extension_member_with_pointers()
    {
        var response = await Http.ExecuteAsync(Problems.Validation([new FieldError("#/format", "Must be one of: csv, json.")]));

        Assert.Equal(422, response.Status);
        var error = Assert.Single(response.Body["errors"]!.AsArray())!;
        Assert.Equal("#/format", (string?)error["pointer"]);
        Assert.Equal("Must be one of: csv, json.", (string?)error["detail"]);
    }

    [Fact]
    public async Task Unavailable_tells_the_caller_when_to_retry()
    {
        var response = await Http.ExecuteAsync(Problems.Unavailable(TimeSpan.FromSeconds(30)));

        Assert.Equal(503, response.Status);
        Assert.Equal("30", response.Headers.RetryAfter);
    }

    [Fact]
    public async Task The_trace_id_is_included_when_a_trace_is_active()
    {
        using var activity = new Activity("test").Start();

        var response = await Http.ExecuteAsync(Problems.NotFound());

        Assert.Equal(activity.TraceId.ToString(), (string?)response.Body["traceId"]);
    }
}
