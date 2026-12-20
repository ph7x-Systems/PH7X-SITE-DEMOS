using Azure.Storage.Queues.Models;
using Contoso.Intake.Configuration;
using Contoso.Intake.Messaging;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Contoso.Intake.Processing;

public sealed class ProcessorFunction(RequestProcessor processor, IRequestQueue queue, ILogger<ProcessorFunction> logger)
{
    #region queue-trigger
    [Function("ProcessExport")]
    public async Task RunAsync(
        [QueueTrigger(QueueNames.Requests, Connection = StorageOptions.ConnectionName)] QueueMessage message,
        CancellationToken cancellationToken)
    {
        var text = message.Body.ToString();
        var outcome = await processor.ProcessAsync(text, message.DequeueCount, cancellationToken);
        if (outcome.Kind == OutcomeKind.Rejected)
        {
            // Retrying cannot fix this message: park it now instead of after maxDequeueCount deliveries.
            await queue.SendToPoisonAsync(text, CancellationToken.None);
            logger.LogWarning("Message {MessageId} parked in {Queue}: {Reason}",
                message.MessageId, QueueNames.Poison, outcome.Reason);
        }
    }
    #endregion
}
