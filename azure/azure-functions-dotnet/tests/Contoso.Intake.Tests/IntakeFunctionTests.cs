using Azure;
using Contoso.Intake.Idempotency;
using Contoso.Intake.Messaging;

namespace Contoso.Intake.Tests;

public sealed class IntakeFunctionTests
{
    private readonly Harness harness = new();

    private async Task<Executed> SubmitAsync(Microsoft.AspNetCore.Http.HttpRequest request) =>
        await Http.ExecuteAsync(await harness.Intake.SubmitAsync(request, CancellationToken.None));

    [Fact]
    public async Task A_valid_request_is_recorded_enqueued_and_answered_202()
    {
        var response = await SubmitAsync(Http.Post(Fixtures.ValidBody));

        Assert.Equal(202, response.Status);
        Assert.Equal("/api/exports/" + Fixtures.Key, response.Headers.Location);
        Assert.Equal("accepted", (string?)response.Body["state"]);
        Assert.Equal(RequestState.Accepted, harness.Row()!.State);
        Assert.True(WorkMessageCodec.TryDecode(Assert.Single(harness.Queue.Sent), out var message, out _));
        Assert.Equal(Fixtures.Key, message.IdempotencyKey);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData(null)]
    public async Task A_body_that_is_not_utf8_json_gets_415(string? contentType)
    {
        var response = await SubmitAsync(Http.Post(Fixtures.ValidBody, contentType));

        Assert.Equal(415, response.Status);
        Assert.Empty(harness.Queue.Sent);
    }

    [Fact]
    public async Task Json_declared_as_utf8_is_accepted() =>
        Assert.Equal(202, (await SubmitAsync(Http.Post(Fixtures.ValidBody, "application/json; charset=utf-8"))).Status);

    [Fact]
    public async Task A_missing_key_gets_400_and_nothing_is_recorded()
    {
        var response = await SubmitAsync(Http.Post(Fixtures.ValidBody, key: null));

        Assert.Equal(400, response.Status);
        Assert.Equal("Idempotency-Key is missing", (string?)response.Body["title"]);
        Assert.Null(harness.Row());
    }

    [Fact]
    public async Task An_unquoted_key_gets_400_with_the_reason()
    {
        var response = await SubmitAsync(Http.Post(Fixtures.ValidBody, key: Fixtures.Key));

        Assert.Equal(400, response.Status);
        Assert.Contains("quoted string", (string?)response.Body["detail"]);
    }

    [Fact]
    public async Task A_declared_length_over_the_limit_gets_413()
    {
        harness.IntakeOptions.MaxBodyBytes = 1024;
        var request = Http.Post(Fixtures.ValidBody);
        request.ContentLength = 4096;

        Assert.Equal(413, (await SubmitAsync(request)).Status);
    }

    [Fact]
    public async Task A_body_over_the_limit_without_a_declared_length_gets_413()
    {
        harness.IntakeOptions.MaxBodyBytes = 1024;
        var padded = Fixtures.ValidBody.Replace("{", "{" + new string(' ', 2048), StringComparison.Ordinal);

        Assert.Equal(413, (await SubmitAsync(Http.Post(padded, declareLength: false))).Status);
    }

    [Fact]
    public async Task Malformed_json_gets_400() =>
        Assert.Equal(400, (await SubmitAsync(Http.Post("{\"accountId\":"))).Status);

    [Fact]
    public async Task Invalid_fields_get_422_listing_each_error_and_nothing_is_sent()
    {
        var response = await SubmitAsync(Http.Post("""{"accountId":"ACC-1","format":"pdf","from":"2026-11-01","to":"2026-11-30"}"""));

        Assert.Equal(422, response.Status);
        Assert.Equal(2, response.Body["errors"]!.AsArray().Count);
        Assert.Empty(harness.Queue.Sent);
        Assert.Null(harness.Row());
    }

    [Fact]
    public async Task A_retry_before_processing_is_answered_202_and_sent_again()
    {
        await SubmitAsync(Http.Post(Fixtures.ValidBody));
        var retry = await SubmitAsync(Http.Post(Fixtures.ValidBody));

        Assert.Equal(202, retry.Status);
        Assert.Equal(2, harness.Queue.Sent.Count);
    }

    [Fact]
    public async Task A_retry_after_completion_is_answered_without_sending_again()
    {
        await SubmitAsync(Http.Post(Fixtures.ValidBody));
        harness.Table.Seed(harness.Row()! with { State = RequestState.Completed, CompletedAt = Fixtures.Now, Summary = "done" });

        var retry = await SubmitAsync(Http.Post(Fixtures.ValidBody));

        Assert.Equal(202, retry.Status);
        Assert.Equal("completed", (string?)retry.Body["state"]);
        Assert.Single(harness.Queue.Sent);
    }

    [Fact]
    public async Task A_key_reused_with_a_different_body_gets_422()
    {
        await SubmitAsync(Http.Post(Fixtures.ValidBody));

        var reused = await SubmitAsync(Http.Post(Fixtures.ValidBody.Replace("csv", "json", StringComparison.Ordinal)));

        Assert.Equal(422, reused.Status);
        Assert.Equal("Idempotency-Key is already used", (string?)reused.Body["title"]);
        Assert.Single(harness.Queue.Sent);
    }

    #region test-queue-failure
    [Fact]
    public async Task A_queue_failure_gets_503_and_the_same_key_succeeds_on_retry()
    {
        harness.Queue.Failures.Enqueue(new RequestFailedException(500, "Server busy", "ServerBusy", null));

        var first = await SubmitAsync(Http.Post(Fixtures.ValidBody));
        var retry = await SubmitAsync(Http.Post(Fixtures.ValidBody));

        Assert.Equal(503, first.Status);
        Assert.Equal("30", first.Headers.RetryAfter);
        Assert.Equal(202, retry.Status);
        Assert.Single(harness.Queue.Sent);
    }
    #endregion

    [Fact]
    public async Task A_table_failure_gets_503_and_nothing_is_sent()
    {
        harness.Table.Failures.Enqueue(new RequestFailedException(503, "Service unavailable", "ServerBusy", null));

        Assert.Equal(503, (await SubmitAsync(Http.Post(Fixtures.ValidBody))).Status);
        Assert.Empty(harness.Queue.Sent);
    }

    [Fact]
    public async Task The_status_of_an_unknown_key_is_404()
    {
        var result = await harness.Intake.GetStatusAsync(Http.Get("/api/exports/x"), Fixtures.Key, CancellationToken.None);

        Assert.Equal(404, (await Http.ExecuteAsync(result)).Status);
    }

    [Fact]
    public async Task The_status_of_a_known_key_leaves_out_the_internal_error()
    {
        harness.Table.Seed(new RequestRecord(Fixtures.Key, "hash", RequestState.Accepted, Fixtures.Now,
            Attempts: 1, LastError: "TimeoutException"));

        var result = await harness.Intake.GetStatusAsync(Http.Get("/api/exports/x"), Fixtures.Key, CancellationToken.None);
        var response = await Http.ExecuteAsync(result);

        Assert.Equal(200, response.Status);
        Assert.Equal(1, (int?)response.Body["attempts"]);
        Assert.DoesNotContain("TimeoutException", response.Body.ToJsonString());
    }
}
