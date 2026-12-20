using Contoso.Intake.Idempotency;
using Contoso.Intake.Processing;
using Contoso.Intake.Requests;

namespace Contoso.Intake.Tests;

public sealed class RequestProcessorTests
{
    private readonly Harness harness = new();

    private Task<ProcessingOutcome> ProcessAsync(long dequeueCount = 1, CancellationToken cancellationToken = default) =>
        harness.Processor.ProcessAsync(Fixtures.Encoded(), dequeueCount, cancellationToken);

    [Fact]
    public async Task A_message_is_handled_once_and_recorded_as_completed()
    {
        var outcome = await ProcessAsync();

        Assert.Equal(OutcomeKind.Completed, outcome.Kind);
        Assert.Equal(1, harness.Handler.Calls);
        var row = harness.Row()!;
        Assert.Equal(RequestState.Completed, row.State);
        Assert.Equal("done", row.Summary);
    }

    [Fact]
    public async Task A_second_delivery_after_completion_does_no_work()
    {
        await ProcessAsync();

        var outcome = await ProcessAsync(dequeueCount: 1);

        Assert.Equal(OutcomeKind.Duplicate, outcome.Kind);
        Assert.Equal(1, harness.Handler.Calls);
    }

    [Fact]
    public async Task A_delivery_while_another_holds_the_claim_does_no_work()
    {
        harness.Table.Seed(new RequestRecord(Fixtures.Key, PayloadHash.Compute(Fixtures.Request),
            RequestState.Processing, Fixtures.Now, LeaseUntil: Fixtures.Now.AddMinutes(3), Attempts: 1));

        Assert.Equal(OutcomeKind.DuplicateInFlight, (await ProcessAsync()).Kind);
        Assert.Equal(0, harness.Handler.Calls);
    }

    [Fact]
    public async Task A_message_that_is_not_a_work_message_is_rejected_without_touching_storage()
    {
        var outcome = await harness.Processor.ProcessAsync("{\"hello\":1}", 1, CancellationToken.None);

        Assert.Equal(OutcomeKind.Rejected, outcome.Kind);
        Assert.Null(harness.Row());
    }

    [Fact]
    public async Task A_key_recorded_with_another_payload_is_rejected()
    {
        harness.Table.Seed(new RequestRecord(Fixtures.Key, new string('0', 64), RequestState.Accepted, Fixtures.Now));

        Assert.Equal(OutcomeKind.Rejected, (await ProcessAsync()).Kind);
        Assert.Equal(0, harness.Handler.Calls);
    }

    [Fact]
    public async Task A_transient_failure_gives_the_claim_back_and_throws_so_the_runtime_retries()
    {
        harness.Handler.Behaviour = (_, _) => throw new InvalidOperationException("downstream refused");

        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync());

        var row = harness.Row()!;
        Assert.Equal(RequestState.Accepted, row.State);
        Assert.Equal("InvalidOperationException", row.LastError);

        harness.Handler.Behaviour = (_, _) => Task.FromResult("done");
        Assert.Equal(OutcomeKind.Completed, (await ProcessAsync(dequeueCount: 2)).Kind);
        Assert.Equal(2, harness.Row()!.Attempts);
    }

    #region test-timeout
    [Fact]
    public async Task Work_that_overruns_the_timeout_is_cancelled_released_and_reported()
    {
        harness.Handler.Behaviour = async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return "never";
        };

        var processing = ProcessAsync();
        harness.Clock.Advance(harness.ProcessingOptions.ProcessingTimeout);

        await Assert.ThrowsAsync<TimeoutException>(() => processing);
        Assert.Equal(RequestState.Accepted, harness.Row()!.State);
        Assert.Equal("Timed out.", harness.Row()!.LastError);
    }
    #endregion

    [Fact]
    public async Task A_host_shutdown_releases_the_claim_and_is_not_reported_as_a_timeout()
    {
        using var host = new CancellationTokenSource();
        harness.Handler.Behaviour = async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return "never";
        };

        var processing = ProcessAsync(cancellationToken: host.Token);
        await host.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);
        Assert.Equal(RequestState.Accepted, harness.Row()!.State);
    }

    [Fact]
    public async Task A_permanent_failure_marks_the_request_failed_and_rejects_the_message()
    {
        harness.Handler.Behaviour = (_, _) => throw new PermanentWorkException("Account is closed.");

        var outcome = await ProcessAsync();

        Assert.Equal(OutcomeKind.Rejected, outcome.Kind);
        Assert.Equal(RequestState.Failed, harness.Row()!.State);
        Assert.Equal("Account is closed.", harness.Row()!.LastError);
    }

    [Fact]
    public async Task Logs_carry_the_key_and_the_delivery_count_as_scope()
    {
        await ProcessAsync(dequeueCount: 3);

        var completed = harness.ProcessorLog.Collector.GetSnapshot().Single(r => r.Message == "Export request completed");
        var scope = Assert.IsType<Dictionary<string, object>>(Assert.Single(completed.Scopes));
        Assert.Equal(Fixtures.Key, scope["IdempotencyKey"]);
        Assert.Equal(3L, scope["DequeueCount"]);
    }
}
