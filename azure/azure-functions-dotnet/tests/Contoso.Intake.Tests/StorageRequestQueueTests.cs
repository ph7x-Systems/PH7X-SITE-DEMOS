using Azure;
using Contoso.Intake.Configuration;
using Contoso.Intake.Messaging;
using Microsoft.Extensions.Options;

namespace Contoso.Intake.Tests;

public sealed class StorageRequestQueueTests
{
    private readonly FakeQueueClient requests = new();
    private readonly FakeQueueClient poison = new();

    private StorageRequestQueue Queue(bool createMissing = false) =>
        new(requests, poison, Options.Create(new IntakeOptions { CreateMissingResources = createMissing }));

    [Fact]
    public async Task Work_is_sent_with_the_queue_default_time_to_live()
    {
        await Queue().SendAsync("work", CancellationToken.None);

        Assert.Equal(("work", (TimeSpan?)null), Assert.Single(requests.Sent));
        Assert.Empty(poison.Sent);
    }

    [Fact]
    public async Task A_parked_message_never_expires()
    {
        await Queue().SendToPoisonAsync("bad", CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(-1), Assert.Single(poison.Sent).TimeToLive);
    }

    [Fact]
    public async Task A_missing_queue_is_created_when_the_settings_allow_it()
    {
        requests.IsPresent = false;

        await Queue(createMissing: true).SendAsync("work", CancellationToken.None);

        Assert.Equal(1, requests.CreateCalls);
        Assert.Single(requests.Sent);
    }

    [Fact]
    public async Task A_missing_queue_is_an_error_when_the_settings_do_not_allow_it()
    {
        requests.IsPresent = false;

        var error = await Assert.ThrowsAsync<RequestFailedException>(() => Queue().SendAsync("work", CancellationToken.None));

        Assert.Equal("QueueNotFound", error.ErrorCode);
        Assert.Equal(0, requests.CreateCalls);
    }
}
