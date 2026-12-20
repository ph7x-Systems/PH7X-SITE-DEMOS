namespace Contoso.Intake.Idempotency;

public enum RequestState
{
    Accepted,
    Processing,
    Completed,
    Failed,
}

public sealed record RequestRecord(
    string Key,
    string PayloadHash,
    RequestState State,
    DateTimeOffset AcceptedAt,
    DateTimeOffset? LeaseUntil = null,
    int Attempts = 0,
    DateTimeOffset? CompletedAt = null,
    string? Summary = null,
    string? LastError = null);

public enum AcceptOutcome
{
    Recorded,
    Duplicate,
    DifferentPayload,
}

public sealed record AcceptResult(AcceptOutcome Outcome, RequestRecord Record);

public enum ClaimOutcome
{
    Claimed,
    AlreadyCompleted,
    AlreadyFailed,
    InProgress,
    PayloadMismatch,
}

/// <summary>A held claim: the record as claimed and the version (ETag) that proves it.</summary>
public sealed record Claim(RequestRecord Record, string Version);

public sealed record ClaimResult(ClaimOutcome Outcome, Claim? Claim, RequestRecord Record);

/// <summary>One record per idempotency key, shared by the intake and the processor.</summary>
public interface IIdempotencyStore
{
    Task<AcceptResult> RecordAcceptedAsync(string key, string payloadHash, DateTimeOffset now, CancellationToken cancellationToken);

    Task<ClaimResult> TryClaimAsync(string key, string payloadHash, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>Returns false when the claim was lost before completion could be recorded.</summary>
    Task<bool> CompleteAsync(Claim claim, string summary, DateTimeOffset now, CancellationToken cancellationToken);

    Task<bool> FailAsync(Claim claim, string reason, DateTimeOffset now, CancellationToken cancellationToken);

    Task ReleaseAsync(Claim claim, string reason, CancellationToken cancellationToken);

    Task<RequestRecord?> GetAsync(string key, CancellationToken cancellationToken);
}
