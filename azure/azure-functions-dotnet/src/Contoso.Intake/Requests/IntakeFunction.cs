using Azure;
using Contoso.Intake.Configuration;
using Contoso.Intake.Http;
using Contoso.Intake.Idempotency;
using Contoso.Intake.Messaging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Contoso.Intake.Requests;

public sealed class IntakeFunction(
    SubmissionValidator validator,
    IIdempotencyStore store,
    IRequestQueue queue,
    IOptions<IntakeOptions> options,
    TimeProvider clock,
    ILogger<IntakeFunction> logger)
{
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    #region intake-function
    [Function("SubmitExport")]
    public async Task<IActionResult> SubmitAsync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "exports")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsJson(request.ContentType))
        {
            return Problems.UnsupportedMediaType();
        }

        var key = IdempotencyKey.Parse(request.Headers[IdempotencyKey.HeaderName]);
        if (key.IsMissing)
        {
            return Problems.MissingIdempotencyKey();
        }

        if (!key.IsValid)
        {
            return Problems.InvalidIdempotencyKey(key.Problem!);
        }

        var limit = options.Value.MaxBodyBytes;
        if (await BoundedBody.ReadAsync(request, limit, cancellationToken) is not { } body)
        {
            return Problems.PayloadTooLarge(limit);
        }

        var submission = validator.Validate(body);
        if (submission.IsMalformed)
        {
            return Problems.MalformedJson();
        }

        if (submission.Request is not { } export)
        {
            return Problems.Validation(submission.Errors);
        }

        var hash = PayloadHash.Compute(export);
        try
        {
            var accepted = await store.RecordAcceptedAsync(key.Value!, hash, clock.GetUtcNow(), cancellationToken);
            if (accepted.Outcome == AcceptOutcome.DifferentPayload)
            {
                return Problems.KeyReused();
            }

            // A first request, or a retry whose message may never have been sent, is enqueued.
            // Sending twice is safe: the processor claims each key once.
            if (accepted.Record.State == RequestState.Accepted)
            {
                var message = new WorkMessage(
                    WorkMessage.CurrentVersion, key.Value!, hash, export, accepted.Record.AcceptedAt);
                await queue.SendAsync(WorkMessageCodec.Encode(message), cancellationToken);
            }

            logger.LogInformation("Export request {IdempotencyKey}: {Outcome}, state {State}",
                key.Value, accepted.Outcome, accepted.Record.State);
            return Responses.Accepted(request, accepted.Record);
        }
        catch (RequestFailedException ex)
        {
            // Storage refused or was unreachable after the SDK's own retries. Nothing was
            // promised, so the caller may retry with the same key.
            logger.LogError(ex, "Storage failed for export request {IdempotencyKey} with status {Status}",
                key.Value, ex.Status);
            return Problems.Unavailable(RetryAfter);
        }
    }
    #endregion

    [Function("GetExportStatus")]
    public async Task<IActionResult> GetStatusAsync(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "exports/{key}")] HttpRequest request,
        string key,
        CancellationToken cancellationToken)
    {
        if (!IdempotencyKey.IsAcceptedValue(key))
        {
            return Problems.NotFound();
        }

        try
        {
            var record = await store.GetAsync(key, cancellationToken);
            return record is null ? Problems.NotFound() : Responses.Status(record);
        }
        catch (RequestFailedException ex)
        {
            logger.LogError(ex, "Storage failed reading export request {IdempotencyKey} with status {Status}",
                key, ex.Status);
            return Problems.Unavailable(RetryAfter);
        }
    }

    private static bool IsJson(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var media)
        && media.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
        && (!media.Charset.HasValue || media.Charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase));
}
