using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Contoso.Intake.Requests;

namespace Contoso.Intake.Messaging;

/// <summary>What the intake function puts on the queue.</summary>
public sealed record WorkMessage(
    int Version,
    string IdempotencyKey,
    string PayloadHash,
    ExportRequest Request,
    DateTimeOffset AcceptedAt)
{
    public const int CurrentVersion = 1;
}

/// <summary>
/// Encodes and decodes work messages. Decoding checks the message again: the queue is a
/// boundary too, and anything with write access to it can put a message there.
/// </summary>
public static class WorkMessageCodec
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static string Encode(WorkMessage message) => JsonSerializer.Serialize(message, Options);

    public static bool TryDecode(
        string text,
        [NotNullWhen(true)] out WorkMessage? message,
        [NotNullWhen(false)] out string? error)
    {
        message = null;
        WorkMessage? decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<WorkMessage>(text, Options);
        }
        catch (JsonException)
        {
            error = "The message is not a work message.";
            return false;
        }

        error = decoded switch
        {
            null => "The message is empty.",
            { Version: not WorkMessage.CurrentVersion } => $"Message version {decoded.Version} is not supported.",
            _ when !Requests.IdempotencyKey.IsAcceptedValue(decoded.IdempotencyKey) => "The message carries an invalid idempotency key.",
            _ when !Requests.PayloadHash.IsWellFormed(decoded.PayloadHash) => "The message carries an invalid payload hash.",
            _ when !SubmissionValidator.IsWellFormed(decoded.Request) => "The message carries an invalid request.",
            _ when Requests.PayloadHash.Compute(decoded.Request) != decoded.PayloadHash => "The payload hash does not match the request.",
            _ => null,
        };

        if (error is not null)
        {
            return false;
        }

        message = decoded!;
        return true;
    }
}
