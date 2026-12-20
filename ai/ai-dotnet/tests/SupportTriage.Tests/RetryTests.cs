using System.ClientModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage.Tests;

public sealed class RetryTests
{
    private static readonly ChatMessage[] Ask = [new(ChatRole.User, "Hello")];

    /// <summary>A retrying client whose waits are recorded instead of slept, with a fixed jitter.</summary>
    private static (RetryingChatClient Client, List<TimeSpan> Waits) Retrying(IChatClient inner, double jitter = 0.5)
    {
        var waits = new List<TimeSpan>();
        var client = new RetryingChatClient(inner, new RetryOptions(), new FixedClock(), (wait, token) =>
        {
            token.ThrowIfCancellationRequested();
            waits.Add(wait);
            return Task.CompletedTask;
        }, () => jitter);
        return (client, waits);
    }

    #region test-retry-after
    [Fact]
    public async Task Retry_After_is_a_minimum_and_a_little_jitter_is_added()
    {
        var model = new ScriptedChatClient()
            .ThenThrow(Failures.Http(429, null, ("Retry-After", "2")))
            .Then(Reply.Text("ok"));
        var (client, waits) = Retrying(model, jitter: 0.5);

        await client.GetResponseAsync(Ask);

        Assert.Equal(new[] { TimeSpan.FromSeconds(2.125) }, waits); // 2 s asked + 0.5 x 250 ms
        Assert.Equal(2, model.Calls.Count);
    }
    #endregion

    [Fact]
    public async Task Retry_After_may_be_an_http_date()
    {
        var at = FixedClock.Noon.AddSeconds(3).ToString("r", CultureInfo.InvariantCulture);
        var model = new ScriptedChatClient()
            .ThenThrow(Failures.Http(503, null, ("Retry-After", at)))
            .Then(Reply.Text("ok"));
        var (client, waits) = Retrying(model, jitter: 0);

        await client.GetResponseAsync(Ask);

        Assert.Equal(new[] { TimeSpan.FromSeconds(3) }, waits);
    }

    [Fact]
    public async Task Azure_retry_after_ms_is_preferred_to_retry_after()
    {
        var model = new ScriptedChatClient()
            .ThenThrow(Failures.Http(429, null, ("retry-after-ms", "1500"), ("Retry-After", "9")))
            .Then(Reply.Text("ok"));
        var (client, waits) = Retrying(model, jitter: 0);

        await client.GetResponseAsync(Ask);

        Assert.Equal(new[] { TimeSpan.FromMilliseconds(1500) }, waits);
    }

    [Fact]
    public async Task Without_Retry_After_the_wait_grows_exponentially()
    {
        var model = new ScriptedChatClient()
            .ThenThrow(Failures.Http(503))
            .ThenThrow(Failures.Http(503))
            .Then(Reply.Text("ok"));
        var (client, waits) = Retrying(model, jitter: 0);

        await client.GetResponseAsync(Ask);

        // Half the ceiling plus jitter: ceilings of 1 s and 2 s, jitter 0.
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1000) }, waits);
    }

    [Fact]
    public async Task A_wait_longer_than_the_request_may_spend_fails_fast_instead_of_sleeping()
    {
        var model = new ScriptedChatClient().ThenThrow(Failures.Http(429, null, ("Retry-After", "60")));
        var (client, waits) = Retrying(model);

        var busy = await Assert.ThrowsAsync<ModelBusyException>(() => client.GetResponseAsync(Ask));

        Assert.True(busy.RequestedWait >= TimeSpan.FromSeconds(60));
        Assert.IsType<ClientResultException>(busy.InnerException);
        Assert.Empty(waits);
        Assert.Single(model.Calls);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(422)]
    public async Task A_request_the_service_refused_is_not_sent_again(int status)
    {
        var model = new ScriptedChatClient().ThenThrow(Failures.Http(status));
        var (client, waits) = Retrying(model);

        var failure = await Assert.ThrowsAsync<ClientResultException>(() => client.GetResponseAsync(Ask));

        Assert.Equal(status, failure.Status);
        Assert.Single(model.Calls);
        Assert.Empty(waits);
    }

    #region test-quota-not-retried
    [Theory]
    [InlineData("insufficient_quota", "insufficient_quota")]
    [InlineData("invalid_request_error", "organization_spend_limit_exceeded")]
    public async Task A_429_for_quota_or_billing_is_not_retried_even_with_Retry_After(string type, string code)
    {
        var model = new ScriptedChatClient()
            .ThenThrow(Failures.Http(429, Failures.OpenAIError(type, code), ("Retry-After", "1")));
        var (client, waits) = Retrying(model);

        await Assert.ThrowsAsync<ClientResultException>(() => client.GetResponseAsync(Ask));

        Assert.Single(model.Calls);
        Assert.Empty(waits);
    }
    #endregion

    [Fact]
    public async Task After_the_last_attempt_the_original_failure_is_rethrown()
    {
        var model = new ScriptedChatClient { Otherwise = (_, _, _) => throw Failures.Http(429, null, ("Retry-After", "0")) };
        var (client, waits) = Retrying(model, jitter: 0);

        var failure = await Assert.ThrowsAsync<ClientResultException>(() => client.GetResponseAsync(Ask));

        Assert.Equal(429, failure.Status);
        Assert.Equal(3, model.Calls.Count);
        Assert.Equal(2, waits.Count);
    }

    [Fact]
    public async Task A_connection_failure_is_retried()
    {
        var model = new ScriptedChatClient()
            .ThenThrow(new HttpRequestException("Simulated connection refused."))
            .Then(Reply.Text("ok"));
        var (client, _) = Retrying(model);

        var response = await client.GetResponseAsync(Ask);

        Assert.Equal("ok", response.Text);
        Assert.Equal(2, model.Calls.Count);
    }

    [Theory]
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(502, true)]
    [InlineData(503, true)]
    [InlineData(504, true)]
    [InlineData(409, false)]
    [InlineData(501, false)]
    public void Only_statuses_that_waiting_can_fix_are_retried(int status, bool retried)
    {
        var decision = TransientFailure.Classify(status, _ => null, null, FixedClock.Noon);

        Assert.Equal(retried, decision.Retry);
    }

    #region test-stream-not-replayed
    [Fact]
    public async Task A_stream_that_fails_after_its_first_update_is_not_replayed()
    {
        var model = new StreamingClient(
            () => Updates(Failures.Http(503), "Hel"),
            () => Updates(null, "Hello"));
        var (client, waits) = Retrying(model);
        var received = new List<string>();

        await Assert.ThrowsAsync<ClientResultException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(Ask))
            {
                received.Add(update.Text);
            }
        });

        Assert.Equal(new[] { "Hel" }, received); // the caller saw part of an answer: replaying would duplicate it
        Assert.Equal(1, model.Calls);
        Assert.Empty(waits);
    }
    #endregion

    [Fact]
    public async Task A_stream_that_fails_before_its_first_update_is_retried()
    {
        var model = new StreamingClient(
            () => Updates(Failures.Http(503)),
            () => Updates(null, "Hello"));
        var (client, waits) = Retrying(model);
        var received = new List<string>();

        await foreach (var update in client.GetStreamingResponseAsync(Ask))
        {
            received.Add(update.Text);
        }

        Assert.Equal(new[] { "Hello" }, received);
        Assert.Equal(2, model.Calls);
        Assert.Single(waits);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Updates(Exception? failAtEnd, params string[] texts)
    {
        foreach (var text in texts)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
        }

        await Task.Yield();
        if (failAtEnd is not null)
        {
            throw failAtEnd;
        }
    }

    /// <summary>Streams one scripted sequence per call.</summary>
    private sealed class StreamingClient(params Func<IAsyncEnumerable<ChatResponseUpdate>>[] attempts) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            attempts[Calls++]();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

public sealed class CancellationTests
{
    private const string AnaAsksForARefund = "Hi, I would like to return ORD-104233. Can I get my money back?";

    private static async Task<ChatResponse> Hang(IReadOnlyList<ChatMessage> messages, ChatOptions? options, CancellationToken token)
    {
        await Task.Delay(Timeout.Infinite, token);
        throw new InvalidOperationException("unreachable");
    }

    [Fact]
    public async Task A_caller_who_has_already_cancelled_reaches_no_model()
    {
        var model = new ScriptedChatClient().Then(Reply.Triage(RequestKind.Account, null));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in.", new CancellationToken(canceled: true)));

        Assert.Empty(model.Calls);
    }

    #region test-deadline-vs-caller
    [Fact]
    public async Task When_the_services_own_deadline_passes_a_person_takes_over()
    {
        var model = new ScriptedChatClient().Then(Hang);
        var service = Build.Service(model, options: new TriageOptions { Timeout = TimeSpan.FromMilliseconds(100) });

        var outcome = await service.TriageAsync(SampleCustomers.Ana, "I cannot log in.", default);

        Assert.Equal(Route.HumanQueue, outcome.Decision.Route);
        Assert.Contains("deadline", outcome.Decision.Reason);
    }

    [Fact]
    public async Task When_the_caller_cancels_the_cancellation_propagates()
    {
        var model = new ScriptedChatClient().Then(Hang);
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in.", caller.Token));
    }
    #endregion

    [Fact]
    public async Task Cancelling_during_a_retry_wait_ends_the_wait()
    {
        var model = new ScriptedChatClient().ThenThrow(Failures.Http(429, null, ("Retry-After", "5")));
        var client = new RetryingChatClient(model);
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var started = TimeProvider.System.GetTimestamp();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetResponseAsync([new(ChatRole.User, "Hello")], cancellationToken: caller.Token));

        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(4));
        Assert.Single(model.Calls);
    }

    [Fact]
    public async Task A_slow_order_store_cannot_hold_a_request_past_its_deadline()
    {
        var slowStore = InMemoryOrderStore.Sample(new FixedClock().Today, latency: TimeSpan.FromSeconds(30));
        var model = new ScriptedChatClient()
            .Then(Reply.LookUp("ORD-104233"))
            .Then(messages => Reply.Triage(RequestKind.Refund, "ORD-104233", $"Lookup said {Reply.LastLookupOutcome(messages)}."));
        var service = Build.Service(model, orders: slowStore, options: new TriageOptions
        {
            Timeout = TimeSpan.FromMilliseconds(600),
            ToolTimeout = TimeSpan.FromMilliseconds(50),
        });
        var started = TimeProvider.System.GetTimestamp();

        var outcome = await service.TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);

        Assert.Equal("unavailable", Reply.LastLookupOutcome(model.Calls[1].Messages));
        Assert.Equal(Route.HumanQueue, outcome.Decision.Route);
        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(10));
    }
}
