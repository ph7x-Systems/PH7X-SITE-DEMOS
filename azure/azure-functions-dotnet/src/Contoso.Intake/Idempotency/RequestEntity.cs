using Azure;
using Azure.Data.Tables;

namespace Contoso.Intake.Idempotency;

/// <summary>The table row behind a <see cref="RequestRecord"/>. One partition per key.</summary>
public sealed class RequestEntity : ITableEntity
{
    public const string Row = "request";

    public string PartitionKey { get; set; } = string.Empty;
    public string RowKey { get; set; } = Row;
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }

    public string PayloadHash { get; set; } = string.Empty;
    public string State { get; set; } = nameof(RequestState.Accepted);
    public DateTimeOffset AcceptedAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Summary { get; set; }
    public string? LastError { get; set; }

    public RequestRecord ToRecord() => new(
        PartitionKey,
        PayloadHash,
        Enum.Parse<RequestState>(State),
        AcceptedAt,
        LeaseUntil,
        Attempts,
        CompletedAt,
        Summary,
        LastError);

    public static RequestEntity From(RequestRecord record) => new()
    {
        PartitionKey = record.Key,
        PayloadHash = record.PayloadHash,
        State = record.State.ToString(),
        AcceptedAt = record.AcceptedAt,
        LeaseUntil = record.LeaseUntil,
        Attempts = record.Attempts,
        CompletedAt = record.CompletedAt,
        Summary = record.Summary,
        LastError = record.LastError,
    };
}
