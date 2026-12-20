using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace SupportTriage.Ai;

public static class TriageTelemetry
{
    /// <summary>Spans and metrics this application writes itself.</summary>
    public const string SourceName = "SupportTriage";

    /// <summary>Spans and metrics written by Microsoft.Extensions.AI's OpenTelemetryChatClient.</summary>
    public const string GenAiSourceName = "SupportTriage.GenAI";

    public static readonly ActivitySource Source = new(SourceName);
    public static readonly Meter Meter = new(SourceName);
    public static readonly Counter<long> Decisions =
        Meter.CreateCounter<long>("support_triage.decisions", "{decision}", "Triage decisions, by route.");

    /// <summary>Changes the cache key whenever the prompt or the record changes, so old answers are not served.</summary>
    public const string PromptVersion = "triage-prompt-v1";
}

public static class TriagePipeline
{
    #region pipeline
    public static IChatClient Build(
        IChatClient model,
        IDistributedCache cache,
        ILoggerFactory loggerFactory,
        RetryOptions? retry = null,
        TimeProvider? clock = null) =>
        model.AsBuilder()
            // The first layer added is the outermost. The tool loop runs here, so every
            // layer below sees one model call at a time.
            .UseFunctionInvocation(loggerFactory, tools =>
            {
                tools.MaximumIterationsPerRequest = 4;       // a ceiling on cost per request
                tools.MaximumConsecutiveErrorsPerRequest = 2;
                tools.IncludeDetailedErrors = false;          // exception text never reaches the model
            })
            // Caches one model call. Below the tool loop, a cache key always contains the
            // tool results the answer depended on, so one customer's data is never served to another.
            .UseDistributedCache(cache, c => c.CacheKeyAdditionalValues = [TriageTelemetry.PromptVersion])
            // Retries one model call, never the loop: a retry must not run a tool twice.
            .Use(inner => new RetryingChatClient(inner, retry, clock))
            // One span per attempt that reached the service: what it saw and what it billed.
            // Set explicitly: an environment variable can otherwise switch content capture on.
            .UseOpenTelemetry(loggerFactory, TriageTelemetry.GenAiSourceName, t => t.EnableSensitiveData = false)
            // Message content is logged only at Trace, which production does not enable.
            .UseLogging(loggerFactory)
            .Build();
    #endregion
}
