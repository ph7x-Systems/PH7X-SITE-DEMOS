using Azure;
using Azure.Data.Tables;
using Azure.Data.Tables.Models;
using Contoso.Intake.Configuration;
using Microsoft.Extensions.Options;

namespace Contoso.Intake.Idempotency;

/// <summary>
/// The idempotency record in Table storage. Every change after the first insert is conditional
/// on the ETag that was read, so two deliveries of the same message cannot both claim it.
/// </summary>
public sealed class TableIdempotencyStore(TableClient table, IOptions<IntakeOptions> options) : IIdempotencyStore
{
    public const int MaxErrorLength = 512;

    public async Task<AcceptResult> RecordAcceptedAsync(
        string key, string payloadHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var entity = new RequestEntity { PartitionKey = key, PayloadHash = payloadHash, AcceptedAt = now };
        try
        {
            await WithTableAsync(() => table.AddEntityAsync(entity, cancellationToken), cancellationToken);
            return new AcceptResult(AcceptOutcome.Recorded, entity.ToRecord());
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            var existing = await GetAsync(key, cancellationToken)
                ?? throw new InvalidOperationException("The record reported as existing could not be read.");
            return new AcceptResult(
                existing.PayloadHash == payloadHash ? AcceptOutcome.Duplicate : AcceptOutcome.DifferentPayload,
                existing);
        }
    }

    #region claim
    public async Task<ClaimResult> TryClaimAsync(
        string key, string payloadHash, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken)
    {
        var entity = await ReadAsync(key, cancellationToken);
        if (entity is null)
        {
            // No intake record (it expired, or another producer sent the message): create it claimed.
            var created = RequestEntity.From(new RequestRecord(
                key, payloadHash, RequestState.Processing, now, now + lease, Attempts: 1));
            try
            {
                var added = await WithTableAsync(() => table.AddEntityAsync(created, cancellationToken), cancellationToken);
                return Claimed(created, added);
            }
            catch (RequestFailedException ex) when (ex.Status == 409)
            {
                entity = await ReadAsync(key, cancellationToken)
                    ?? throw new InvalidOperationException("The record reported as existing could not be read.");
            }
        }

        var record = entity.ToRecord();
        if (record.PayloadHash != payloadHash)
        {
            return new ClaimResult(ClaimOutcome.PayloadMismatch, null, record);
        }

        switch (record.State)
        {
            case RequestState.Completed:
                return new ClaimResult(ClaimOutcome.AlreadyCompleted, null, record);
            case RequestState.Failed:
                return new ClaimResult(ClaimOutcome.AlreadyFailed, null, record);
            case RequestState.Processing when record.LeaseUntil > now:
                return new ClaimResult(ClaimOutcome.InProgress, null, record);
        }

        // Accepted, or Processing with an expired lease: take it, on condition that nobody
        // changed the row since it was read. A 412 means another delivery took it first.
        entity.State = nameof(RequestState.Processing);
        entity.LeaseUntil = now + lease;
        entity.Attempts += 1;
        try
        {
            var updated = await table.UpdateEntityAsync(entity, entity.ETag, TableUpdateMode.Replace, cancellationToken);
            return Claimed(entity, updated);
        }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            return new ClaimResult(ClaimOutcome.InProgress, null, record);
        }
    }
    #endregion

    public Task<bool> CompleteAsync(Claim claim, string summary, DateTimeOffset now, CancellationToken cancellationToken) =>
        ReplaceIfUnchangedAsync(claim, claim.Record with
        {
            State = RequestState.Completed,
            LeaseUntil = null,
            CompletedAt = now,
            Summary = summary,
            LastError = null,
        }, cancellationToken);

    public Task<bool> FailAsync(Claim claim, string reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        ReplaceIfUnchangedAsync(claim, claim.Record with
        {
            State = RequestState.Failed,
            LeaseUntil = null,
            CompletedAt = now,
            LastError = Truncate(reason),
        }, cancellationToken);

    public Task ReleaseAsync(Claim claim, string reason, CancellationToken cancellationToken) =>
        ReplaceIfUnchangedAsync(claim, claim.Record with
        {
            State = RequestState.Accepted,
            LeaseUntil = null,
            LastError = Truncate(reason),
        }, cancellationToken);

    public async Task<RequestRecord?> GetAsync(string key, CancellationToken cancellationToken) =>
        (await ReadAsync(key, cancellationToken))?.ToRecord();

    private async Task<RequestEntity?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await table.GetEntityIfExistsAsync<RequestEntity>(
                key, RequestEntity.Row, cancellationToken: cancellationToken);
            return response.HasValue ? response.Value : null;
        }
        catch (RequestFailedException ex) when (IsMissingTable(ex))
        {
            return null;
        }
    }

    private async Task<bool> ReplaceIfUnchangedAsync(Claim claim, RequestRecord next, CancellationToken cancellationToken)
    {
        try
        {
            await table.UpdateEntityAsync(RequestEntity.From(next), new ETag(claim.Version), TableUpdateMode.Replace, cancellationToken);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            return false;
        }
    }

    private async Task<Response> WithTableAsync(Func<Task<Response>> operation, CancellationToken cancellationToken)
    {
        try
        {
            return await operation();
        }
        catch (RequestFailedException ex) when (IsMissingTable(ex) && options.Value.CreateMissingResources)
        {
            await table.CreateIfNotExistsAsync(cancellationToken);
            return await operation();
        }
    }

    private static ClaimResult Claimed(RequestEntity entity, Response response) =>
        new(ClaimOutcome.Claimed,
            new Claim(entity.ToRecord(), response.Headers.ETag?.ToString()
                ?? throw new InvalidOperationException("Table storage returned no ETag.")),
            entity.ToRecord());

    private static bool IsMissingTable(RequestFailedException ex) =>
        ex.ErrorCode == TableErrorCode.TableNotFound.ToString();

    private static string Truncate(string text) =>
        text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
}
