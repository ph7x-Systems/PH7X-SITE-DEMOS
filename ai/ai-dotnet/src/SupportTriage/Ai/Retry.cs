using System.ClientModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace SupportTriage.Ai;

public sealed record RetryOptions
{
    /// <summary>Attempts in total, the first one included.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>First backoff when the service gives no Retry-After. Doubles per attempt.</summary>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Longest single wait this request accepts, whatever the service asks for.</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Longest time spent waiting across all retries of one call.</summary>
    public TimeSpan MaxTotalDelay { get; init; } = TimeSpan.FromSeconds(20);
}

/// <summary>The service asked for a longer wait than this request may spend. Tell the user; do not hold the thread.</summary>
public sealed class ModelBusyException(TimeSpan requestedWait, Exception inner)
    : Exception($"The model service asked to wait {requestedWait.TotalSeconds:0.#} s, longer than this request may wait.", inner)
{
    public TimeSpan RequestedWait { get; } = requestedWait;
}

public readonly record struct RetryDecision(bool Retry, TimeSpan? RetryAfter, string Reason)
{
    public static RetryDecision After(TimeSpan? retryAfter, string reason) => new(true, retryAfter, reason);
    public static RetryDecision Stop(string reason) => new(false, null, reason);
}

public static class TransientFailure
{
    #region retry-classifier
    /// <summary>
    /// Error codes OpenAI documents with status 429 that waiting does not fix: quota, credit
    /// and spend limits. Retrying them only adds failed requests to the limit.
    /// </summary>
    private static readonly HashSet<string> NeedsAPerson = new(StringComparer.Ordinal)
    {
        "insufficient_quota", "credit_balance_exhausted", "organization_spend_limit_exceeded",
        "project_spend_limit_exceeded", "organization_usage_limit_exceeded",
    };

    public static RetryDecision Classify(Exception failure, DateTimeOffset now) => failure switch
    {
        ClientResultException { Status: 0 } => RetryDecision.After(null, "no response"),
        ClientResultException e => Classify(e.Status, HeaderReader(e), BodyOf(e), now),
        HttpRequestException { StatusCode: null } => RetryDecision.After(null, "connection failure"),
        HttpRequestException { StatusCode: { } status } => Classify((int)status, _ => null, null, now),
        TimeoutException or TaskCanceledException { InnerException: TimeoutException } =>
            RetryDecision.After(null, "network timeout"),
        _ => RetryDecision.Stop(failure.GetType().Name),
    };

    public static RetryDecision Classify(int status, Func<string, string?> header, string? body, DateTimeOffset now)
    {
        if (status == 429 && ErrorCodes(body).Any(NeedsAPerson.Contains))
        {
            return RetryDecision.Stop("429 for quota or billing: a person has to act");
        }

        return status is 408 or 429 or 500 or 502 or 503 or 504
            ? RetryDecision.After(RetryAfter(header, now), $"status {status}")
            : RetryDecision.Stop($"status {status}");
    }

    /// <summary>Azure OpenAI sends retry-after-ms. OpenAI sends Retry-After in seconds. HTTP also allows a date.</summary>
    public static TimeSpan? RetryAfter(Func<string, string?> header, DateTimeOffset now)
    {
        if (double.TryParse(header("retry-after-ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms >= 0)
        {
            return TimeSpan.FromMilliseconds(ms);
        }

        var value = header("Retry-After");
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        if (DateTimeOffset.TryParseExact(value, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
        {
            return at > now ? at - now : TimeSpan.Zero;
        }

        return null;
    }
    #endregion

    private static Func<string, string?> HeaderReader(ClientResultException e)
    {
        var headers = e.GetRawResponse()?.Headers;
        return name => headers is not null && headers.TryGetValue(name, out var value) ? value : null;
    }

    private static string? BodyOf(ClientResultException e)
    {
        try
        {
            return e.GetRawResponse()?.Content?.ToString();
        }
        catch (InvalidOperationException)
        {
            return null; // the content was streamed and is gone; classify by status alone
        }
    }

    /// <summary>The error.type and error.code of an OpenAI-style error body, when there is one.</summary>
    private static IEnumerable<string> ErrorCodes(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            yield break;
        }

        JsonElement error;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("error", out var found) || found.ValueKind != JsonValueKind.Object)
            {
                yield break;
            }

            error = found.Clone();
        }
        catch (JsonException)
        {
            yield break;
        }

        foreach (var name in new[] { "type", "code" })
        {
            if (error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                yield return value.GetString()!;
            }
        }
    }
}

#region retry-client
/// <summary>
/// Retries one model call. It sits below the tool loop, so a retry never runs a tool twice,
/// and the SDK's own retries are switched off, so there is exactly one retry layer.
/// </summary>
public sealed class RetryingChatClient(
    IChatClient inner,
    RetryOptions? options = null,
    TimeProvider? clock = null,
    Func<TimeSpan, CancellationToken, Task>? delay = null,
    Func<double>? jitter = null) : DelegatingChatClient(inner)
{
    private readonly RetryOptions _options = options ?? new RetryOptions();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay =
        delay ?? ((wait, token) => Task.Delay(wait, clock ?? TimeProvider.System, token));
    private readonly Func<double> _jitter = jitter ?? Random.Shared.NextDouble;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var history = messages as IReadOnlyCollection<ChatMessage> ?? messages.ToList();
        var waited = TimeSpan.Zero;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await base.GetResponseAsync(history, options, cancellationToken);
            }
            catch (Exception failure) when (!IsCallerCancellation(failure, cancellationToken))
            {
                waited += await WaitBeforeRetryAsync(failure, attempt, waited, cancellationToken);
            }
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var history = messages as IReadOnlyCollection<ChatMessage> ?? messages.ToList();
        var waited = TimeSpan.Zero;
        for (var attempt = 1; ; attempt++)
        {
            await using var updates = base.GetStreamingResponseAsync(history, options, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            bool any;
            try
            {
                any = await updates.MoveNextAsync();
            }
            catch (Exception failure) when (!IsCallerCancellation(failure, cancellationToken))
            {
                waited += await WaitBeforeRetryAsync(failure, attempt, waited, cancellationToken);
                continue;
            }

            // From the first update on, a failure is the caller's to handle: replaying the
            // request would repeat output the caller has already consumed.
            if (!any)
            {
                yield break;
            }

            yield return updates.Current;
            while (await updates.MoveNextAsync())
            {
                yield return updates.Current;
            }

            yield break;
        }
    }

    private async Task<TimeSpan> WaitBeforeRetryAsync(Exception failure, int attempt, TimeSpan waited, CancellationToken token)
    {
        var decision = TransientFailure.Classify(failure, _clock.GetUtcNow());
        if (!decision.Retry || attempt >= _options.MaxAttempts)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        // Retry-After is a minimum: wait at least that long, plus a little, so clients
        // throttled together do not return together. Without it, back off exponentially.
        var wait = decision.RetryAfter is { } asked
            ? asked + TimeSpan.FromMilliseconds(250 * _jitter())
            : Backoff(attempt);

        if (wait > _options.MaxDelay || waited + wait > _options.MaxTotalDelay)
        {
            throw new ModelBusyException(wait, failure);
        }

        await _delay(wait, token);
        return wait;
    }

    private TimeSpan Backoff(int attempt)
    {
        var ceiling = Math.Min(_options.MaxDelay.TotalMilliseconds, _options.BaseDelay.TotalMilliseconds * Math.Pow(2, attempt - 1));
        return TimeSpan.FromMilliseconds(ceiling / 2 + ceiling / 2 * _jitter());
    }

    private static bool IsCallerCancellation(Exception failure, CancellationToken token) =>
        failure is OperationCanceledException && token.IsCancellationRequested;
}
#endregion
