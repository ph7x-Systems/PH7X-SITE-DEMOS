using Contoso.Intake.Configuration;
using Contoso.Intake.Idempotency;
using Contoso.Intake.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Contoso.Intake.Processing;

public enum OutcomeKind
{
    Completed,
    Duplicate,
    DuplicateInFlight,
    Rejected,
}

public sealed record ProcessingOutcome(OutcomeKind Kind, string? Reason = null)
{
    public static readonly ProcessingOutcome Completed = new(OutcomeKind.Completed);
    public static readonly ProcessingOutcome Duplicate = new(OutcomeKind.Duplicate);
    public static readonly ProcessingOutcome DuplicateInFlight = new(OutcomeKind.DuplicateInFlight);

    public static ProcessingOutcome Rejected(string reason) => new(OutcomeKind.Rejected, reason);
}

/// <summary>
/// Handles one delivery of a work message. A delivery that throws is retried by the runtime
/// (up to maxDequeueCount); a delivery that returns is finished, whatever the outcome.
/// </summary>
public sealed class RequestProcessor(
    IIdempotencyStore store,
    IWorkHandler handler,
    IOptions<ProcessingOptions> options,
    TimeProvider clock,
    ILogger<RequestProcessor> logger)
{
    #region processor
    public async Task<ProcessingOutcome> ProcessAsync(
        string messageText, long dequeueCount, CancellationToken cancellationToken)
    {
        if (!WorkMessageCodec.TryDecode(messageText, out var message, out var error))
        {
            logger.LogWarning("Rejected a queue message: {Reason}", error);
            return ProcessingOutcome.Rejected(error);
        }

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["IdempotencyKey"] = message.IdempotencyKey,
            ["DequeueCount"] = dequeueCount,
        });
        if (dequeueCount > 1)
        {
            logger.LogWarning("Delivery {DequeueCount} of an export request", dequeueCount);
        }

        var settings = options.Value;
        var claim = await store.TryClaimAsync(
            message.IdempotencyKey, message.PayloadHash, clock.GetUtcNow(), settings.ClaimLease, cancellationToken);
        switch (claim.Outcome)
        {
            case ClaimOutcome.PayloadMismatch:
                logger.LogWarning("Rejected: the key was recorded with a different payload");
                return ProcessingOutcome.Rejected("The idempotency key was recorded with a different payload.");
            case ClaimOutcome.AlreadyCompleted or ClaimOutcome.AlreadyFailed:
                logger.LogInformation("Duplicate delivery of a finished request ({State})", claim.Record.State);
                return ProcessingOutcome.Duplicate;
            case ClaimOutcome.InProgress:
                // The holder's own message stays on the queue until it succeeds, so this copy can go.
                logger.LogInformation("Another delivery holds this request until {LeaseUntil}", claim.Record.LeaseUntil);
                return ProcessingOutcome.DuplicateInFlight;
        }

        var held = claim.Claim!;
        using var deadline = new CancellationTokenSource(settings.ProcessingTimeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            var summary = await handler.HandleAsync(message, linked.Token);

            // The work is done. Recording that is not abandoned because the host asked to stop.
            if (!await store.CompleteAsync(held, summary, clock.GetUtcNow(), CancellationToken.None))
            {
                logger.LogWarning("The claim was lost before completion was recorded; the work may run again");
            }

            logger.LogInformation("Export request completed");
            return ProcessingOutcome.Completed;
        }
        catch (PermanentWorkException ex)
        {
            logger.LogError(ex, "Export request failed and will not be retried");
            await store.FailAsync(held, ex.Message, clock.GetUtcNow(), CancellationToken.None);
            return ProcessingOutcome.Rejected(ex.Message);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            await ReleaseQuietlyAsync(held, "Timed out.");
            throw new TimeoutException($"Processing exceeded {settings.ProcessingTimeout}.");
        }
        catch (Exception ex)
        {
            // Transient, or the host is stopping: give the claim back and let the runtime retry.
            await ReleaseQuietlyAsync(held, ex.GetType().Name);
            throw;
        }
    }
    #endregion

    private async Task ReleaseQuietlyAsync(Claim claim, string reason)
    {
        try
        {
            await store.ReleaseAsync(claim, reason, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The lease still expires on its own; the original failure is the one to report.
            logger.LogWarning(ex, "Could not release the claim; it expires at {LeaseUntil}", claim.Record.LeaseUntil);
        }
    }
}
