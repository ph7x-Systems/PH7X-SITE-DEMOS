using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage.Tests;

#region scripted-client
/// <summary>
/// A deterministic IChatClient for tests. Each call takes the next scripted step and records
/// what the pipeline sent, so a test can assert on the request as well as on the outcome.
/// </summary>
public sealed class ScriptedChatClient(string modelId = "scripted-model") : IChatClient
{
    public delegate Task<ChatResponse> Step(IReadOnlyList<ChatMessage> messages, ChatOptions? options, CancellationToken token);

    private readonly ConcurrentQueue<Step> _steps = new();

    public List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    /// <summary>Used when the script runs out. Unset, an extra call fails the test.</summary>
    public Step? Otherwise { get; set; }

    public ScriptedChatClient Then(Step step)
    {
        _steps.Enqueue(step);
        return this;
    }

    public ScriptedChatClient Then(Func<IReadOnlyList<ChatMessage>, ChatResponse> reply) =>
        Then((messages, _, _) => Task.FromResult(reply(messages)));

    public ScriptedChatClient Then(ChatResponse response) => Then(_ => response);

    public ScriptedChatClient ThenThrow(Exception failure) => Then((_, _, _) => Task.FromException<ChatResponse>(failure));

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sent = messages.ToList();
        lock (Calls)
        {
            Calls.Add((sent, options));
        }

        var step = _steps.TryDequeue(out var next) ? next
            : Otherwise ?? throw new InvalidOperationException("The script has no step left for this call.");
        return step(sent, options, cancellationToken);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata("scripted", null, modelId)
        : serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
    }
}
#endregion

public static class Reply
{
    public static ChatResponse Text(string text, ChatFinishReason? finish = null, long input = 100, long output = 20) =>
        new(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = "scripted-model",
            FinishReason = finish ?? ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output },
        };

    public static ChatResponse Triage(RequestKind kind, string? orderNumber, string summary = "A summary.", bool human = false) =>
        Text(JsonSerializer.Serialize(new TriageResult(kind, orderNumber, summary, human), TriageJson.Options));

    public static ChatResponse ToolCall(string name, Dictionary<string, object?> arguments, string callId = "call_1") =>
        new(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent(callId, name, arguments)]))
        {
            ModelId = "scripted-model",
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20, TotalTokenCount = 120 },
        };

    public static ChatResponse LookUp(string orderNumber) =>
        ToolCall(OrderLookupTool.Name, new() { ["orderNumber"] = orderNumber });

    /// <summary>The outcome field of the last tool result in a request, or null when there is none.</summary>
    public static string? LastLookupOutcome(IReadOnlyList<ChatMessage> messages)
    {
        var result = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().LastOrDefault();
        if (result?.Result is null)
        {
            return null;
        }

        var json = result.Result as JsonElement? ?? JsonSerializer.SerializeToElement(result.Result);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("outcome", out var outcome) ? outcome.GetString() : null;
    }
}

public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public static readonly DateTimeOffset Noon = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public FixedClock() : this(Noon)
    {
    }

    public DateOnly Today => DateOnly.FromDateTime(now.UtcDateTime);

    public override DateTimeOffset GetUtcNow() => now;
}

public sealed class CountingOrderStore(IOrderStore inner) : IOrderStore
{
    private int _reads;

    public int Reads => _reads;

    public Task<Order?> FindAsync(CustomerId customer, OrderNumber number, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return inner.FindAsync(customer, number, cancellationToken);
    }
}

/// <summary>Builds the service the way the console app does, around any model.</summary>
public static class Build
{
    public static IDistributedCache Cache() => new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    public static TriageService Service(
        IChatClient model, IDistributedCache? cache = null, IOrderStore? orders = null, TriageOptions? options = null)
    {
        var clock = new FixedClock();
        var pipeline = TriagePipeline.Build(model, cache ?? Cache(), NullLoggerFactory.Instance, clock: clock);
        return new TriageService(pipeline, orders ?? InMemoryOrderStore.Sample(clock.Today), new SupportPolicy(clock), options);
    }
}

/// <summary>
/// Real <see cref="ClientResultException"/>s, the type the OpenAI library throws, built by sending a
/// request through a System.ClientModel pipeline to a handler that answers with the given status.
/// </summary>
public static class Failures
{
    public static ClientResultException Http(int status, string? body = null, params (string Name, string Value)[] headers)
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body ?? "{}", Encoding.UTF8, "application/json"),
            };
            foreach (var (name, value) in headers)
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }

            return response;
        });
        var pipeline = ClientPipeline.Create(new ClientPipelineOptions
        {
            Transport = new HttpClientPipelineTransport(new HttpClient(handler)),
            RetryPolicy = new ClientRetryPolicy(0),
        });
        using var message = pipeline.CreateMessage();
        message.Request.Method = "POST";
        message.Request.Uri = new Uri("https://api.example.org/v1/chat/completions");
        pipeline.Send(message);
        return new ClientResultException(message.ExtractResponse()!);
    }

    public static string OpenAIError(string type, string code) =>
        JsonSerializer.Serialize(new { error = new { message = "Simulated error.", type, code } });
}

public sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        answer(request);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(answer(request));
}

/// <summary>Collects spans and measurements of one source, for one trace, while a test runs.</summary>
public sealed class TelemetryCapture : IDisposable
{
    private const string TestSourceName = "SupportTriage.Tests";
    private static readonly ActivitySource TestSource = new(TestSourceName);
    private readonly ActivityListener _spans;
    private readonly MeterListener _meters;
    private readonly Activity _root;

    public TelemetryCapture(string sourceName)
    {
        _spans = new ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName || s.Name == TestSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => Spans.Enqueue(a),
        };
        ActivitySource.AddActivityListener(_spans);
        _meters = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == sourceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meters.SetMeasurementEventCallback<int>((i, v, t, _) => Record(i, v, t));
        _meters.SetMeasurementEventCallback<long>((i, v, t, _) => Record(i, v, t));
        _meters.SetMeasurementEventCallback<double>((i, v, t, _) => Record(i, v, t));
        _meters.Start();
        _root = TestSource.StartActivity("test")!;
    }

    public ConcurrentQueue<Activity> Spans { get; } = new();

    public ConcurrentQueue<(string Instrument, double Value, Dictionary<string, object?> Tags)> Measurements { get; } = new();

    /// <summary>The spans of this test's trace, from the given source, in the order they ended.</summary>
    public List<Activity> SpansOf(string sourceName) =>
        Spans.Where(s => s.Source.Name == sourceName && s.TraceId == _root.TraceId).ToList();

    public void Dispose()
    {
        _root.Dispose();
        _meters.Dispose();
        _spans.Dispose();
    }

    private void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var copy = new Dictionary<string, object?>();
        foreach (var tag in tags)
        {
            copy[tag.Key] = tag.Value;
        }

        Measurements.Enqueue((instrument.Name, value, copy));
    }
}
