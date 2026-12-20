using Azure;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Contoso.Intake.Configuration;
using Microsoft.Extensions.Options;

namespace Contoso.Intake.Messaging;

public interface IRequestQueue
{
    Task SendAsync(string messageText, CancellationToken cancellationToken);

    Task SendToPoisonAsync(string messageText, CancellationToken cancellationToken);
}

/// <summary>Sends work and rejected messages with the Queue Storage SDK.</summary>
public sealed class StorageRequestQueue(QueueClient requests, QueueClient poison, IOptions<IntakeOptions> options)
    : IRequestQueue
{
    #region poison-send
    // A parked message waits for a person, so it is sent with no expiry (a time-to-live of -1).
    public static readonly TimeSpan NeverExpires = TimeSpan.FromSeconds(-1);

    public Task SendToPoisonAsync(string messageText, CancellationToken cancellationToken) =>
        SendAsync(poison, messageText, NeverExpires, cancellationToken);
    #endregion

    public Task SendAsync(string messageText, CancellationToken cancellationToken) =>
        SendAsync(requests, messageText, timeToLive: null, cancellationToken);

    private async Task SendAsync(QueueClient queue, string text, TimeSpan? timeToLive, CancellationToken cancellationToken)
    {
        try
        {
            await queue.SendMessageAsync(text, visibilityTimeout: null, timeToLive, cancellationToken);
        }
        catch (RequestFailedException ex) when (
            ex.ErrorCode == QueueErrorCode.QueueNotFound.ToString() && options.Value.CreateMissingResources)
        {
            await queue.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
            await queue.SendMessageAsync(text, visibilityTimeout: null, timeToLive, cancellationToken);
        }
    }
}
