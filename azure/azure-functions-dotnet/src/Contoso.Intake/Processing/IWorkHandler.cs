using Contoso.Intake.Messaging;

namespace Contoso.Intake.Processing;

/// <summary>The work a message asks for. It must be safe to run more than once.</summary>
public interface IWorkHandler
{
    /// <summary>Does the work and returns a short summary to record.</summary>
    Task<string> HandleAsync(WorkMessage message, CancellationToken cancellationToken);
}

/// <summary>Thrown by a handler when retrying cannot succeed.</summary>
public sealed class PermanentWorkException(string message) : Exception(message);

/// <summary>
/// Stand-in for the real export: it works out what the export covers and returns a summary.
/// Replace it with the work your function exists to do.
/// </summary>
public sealed class ExportJobHandler : IWorkHandler
{
    public Task<string> HandleAsync(WorkMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = message.Request;
        var days = request.To.DayNumber - request.From.DayNumber + 1;
        return Task.FromResult(FormattableString.Invariant(
            $"{request.Format} export of {days} day(s) for {request.AccountId} prepared"));
    }
}
