using Azure.Storage.Queues.Models;
using Contoso.Intake.Idempotency;

namespace Contoso.Intake.Tests;

public sealed class ProcessorFunctionTests
{
    private readonly Harness harness = new();

    private static QueueMessage Delivery(string text, long dequeueCount = 1) =>
        QueuesModelFactory.QueueMessage("message-1", "pop-1", BinaryData.FromString(text), dequeueCount);

    [Fact]
    public async Task A_message_that_cannot_succeed_is_parked_at_once()
    {
        await harness.Function.RunAsync(Delivery("not a work message"), CancellationToken.None);

        Assert.Equal("not a work message", Assert.Single(harness.Queue.Parked));
    }

    [Fact]
    public async Task A_completed_message_is_not_parked()
    {
        await harness.Function.RunAsync(Delivery(Fixtures.Encoded()), CancellationToken.None);

        Assert.Empty(harness.Queue.Parked);
        Assert.Equal(RequestState.Completed, harness.Row()!.State);
    }

    [Fact]
    public async Task A_transient_failure_escapes_so_the_runtime_counts_the_delivery()
    {
        harness.Handler.Behaviour = (_, _) => throw new HttpRequestException("connection reset");

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            harness.Function.RunAsync(Delivery(Fixtures.Encoded()), CancellationToken.None));
        Assert.Empty(harness.Queue.Parked);
    }
}
