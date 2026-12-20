using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Microsoft.Extensions.AI;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage.Tests;

/// <summary>
/// Integration tests against a SIMULATED service: an in-process HTTP handler that speaks the
/// chat completions wire format. The real OpenAI client builds, sends and parses every request;
/// no network, no credential and no model is involved. They prove the wiring, not a model.
/// </summary>
public sealed class SimulatedServiceTests
{
    private const string AnaAsksForARefund = "Hi, I would like to return ORD-104233. Can I get my money back?";

    [Fact]
    public async Task OpenAI_wiring_round_trip_with_a_tool_call()
    {
        var service = new SimulatedChatService(
            SimulatedChatService.ToolCall("call_1", OrderLookupTool.Name, """{"orderNumber":"ORD-104233"}"""),
            SimulatedChatService.Answer("""{"kind":"Refund","orderNumber":"ORD-104233","summary":"Wants a refund.","customerAskedForHuman":false}"""));
        var model = ModelClients.OpenAI("simulated-model", "simulated-key", new Uri("https://api.example.org/v1/"), service.Transport);

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);

        Assert.Equal(Route.SelfServiceReturn, outcome.Decision.Route);
        Assert.Equal(2, service.Requests.Count);

        var first = service.Requests[0];
        Assert.Equal("/v1/chat/completions", first.Uri.AbsolutePath);
        Assert.Equal("Bearer simulated-key", first.Authorization);
        var body = first.Json.RootElement;
        Assert.Equal("simulated-model", body.GetProperty("model").GetString());
        Assert.Equal(OrderLookupTool.Name, body.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.Equal("json_schema", body.GetProperty("response_format").GetProperty("type").GetString());

        var toolMessage = service.Requests[1].Json.RootElement.GetProperty("messages").EnumerateArray()
            .Single(m => m.GetProperty("role").GetString() == "tool");
        Assert.Equal("call_1", toolMessage.GetProperty("tool_call_id").GetString());
        Assert.Contains("\"found\"", toolMessage.GetProperty("content").GetString());

        Assert.Equal(2 * SimulatedChatService.PromptTokens, outcome.Usage!.InputTokenCount);
    }

    #region test-azure-wiring
    [Fact]
    public async Task Azure_OpenAI_wiring_sends_an_Entra_ID_token_to_the_v1_endpoint()
    {
        var service = new SimulatedChatService(SimulatedChatService.Answer(
            """{"kind":"Account","orderNumber":null,"summary":"Cannot sign in.","customerAskedForHuman":false}"""));
        var credential = new SimulatedCredential();
        var model = ModelClients.AzureOpenAI(new Uri("https://resource.example.org/"), "triage-deployment", credential, service.Transport);

        await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in.", default);

        var request = Assert.Single(service.Requests);
        Assert.Equal("/openai/v1/chat/completions", request.Uri.AbsolutePath);
        Assert.Equal("Bearer simulated-entra-token", request.Authorization);
        Assert.Null(request.ApiKeyHeader);
        Assert.Equal(new[] { ModelClients.AzureOpenAIScope }, credential.ScopesRequested.Distinct());
        Assert.Equal("triage-deployment", request.Json.RootElement.GetProperty("model").GetString());
    }
    #endregion

    [Fact]
    public async Task A_throttled_request_is_sent_exactly_twice_because_there_is_one_retry_layer()
    {
        var service = new SimulatedChatService(
            SimulatedChatService.Throttled(("Retry-After", "0")),
            SimulatedChatService.Answer("""{"kind":"Account","orderNumber":null,"summary":"Cannot sign in.","customerAskedForHuman":false}"""));
        var model = ModelClients.OpenAI("simulated-model", "simulated-key", new Uri("https://api.example.org/v1/"), service.Transport);

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in.", default);

        Assert.Equal(2, service.Requests.Count);
        Assert.Equal(RequestKind.Account, outcome.Triage!.Kind);
    }

    [Fact]
    public async Task Retry_after_ms_is_read_from_the_exception_the_real_client_throws()
    {
        var service = new SimulatedChatService(
            SimulatedChatService.Throttled(("retry-after-ms", "1500")),
            SimulatedChatService.Answer("ok"));
        var waits = new List<TimeSpan>();
        var model = new RetryingChatClient(
            ModelClients.OpenAI("simulated-model", "simulated-key", new Uri("https://api.example.org/v1/"), service.Transport),
            delay: (wait, _) => { waits.Add(wait); return Task.CompletedTask; },
            jitter: () => 0);

        await model.GetResponseAsync([new(ChatRole.User, "Hello")]);

        Assert.Equal(new[] { TimeSpan.FromMilliseconds(1500) }, waits);
    }

    [Fact]
    public async Task A_quota_429_is_sent_once_and_the_request_goes_to_a_person()
    {
        var service = new SimulatedChatService(
            SimulatedChatService.Throttled(("Retry-After", "1")) with { Body = Failures.OpenAIError("insufficient_quota", "insufficient_quota") });
        var model = ModelClients.OpenAI("simulated-model", "simulated-key", new Uri("https://api.example.org/v1/"), service.Transport);

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in.", default);

        Assert.Single(service.Requests);
        Assert.Equal(Route.HumanQueue, outcome.Decision.Route);
        Assert.Contains(nameof(ClientResultException), outcome.Decision.Reason);
    }
}

/// <summary>A scripted chat completions endpoint, in process. It records every request it receives.</summary>
public sealed class SimulatedChatService
{
    public const int PromptTokens = 120;

    private readonly Queue<Canned> _script;

    public SimulatedChatService(params Canned[] script)
    {
        _script = new Queue<Canned>(script);
        Transport = new HttpClientPipelineTransport(new HttpClient(new StubHandler(Respond)));
    }

    public sealed record Canned(int Status, string Body, (string Name, string Value)[] Headers);

    public sealed record Received(Uri Uri, string? Authorization, string? ApiKeyHeader, JsonDocument Json);

    public PipelineTransport Transport { get; }

    public List<Received> Requests { get; } = [];

    public static Canned Answer(string content) => Completion(
        new { role = "assistant", content },
        "stop");

    public static Canned ToolCall(string id, string name, string arguments) => Completion(
        new { role = "assistant", content = (string?)null, tool_calls = new[] { new { id, type = "function", function = new { name, arguments } } } },
        "tool_calls");

    public static Canned Throttled(params (string Name, string Value)[] headers) =>
        new(429, JsonSerializer.Serialize(new { error = new { message = "Simulated rate limit.", type = "requests", code = "rate_limit_exceeded" } }), headers);

    private static Canned Completion(object message, string finishReason) => new(200, JsonSerializer.Serialize(new
    {
        id = "chatcmpl-simulated",
        @object = "chat.completion",
        created = 1765368000,
        model = "simulated-model",
        choices = new[] { new { index = 0, message, finish_reason = finishReason } },
        usage = new { prompt_tokens = PromptTokens, completion_tokens = 18, total_tokens = PromptTokens + 18 },
    }), []);

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        var body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? "{}";
        lock (Requests)
        {
            Requests.Add(new(
                request.RequestUri!,
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("api-key", out var keys) ? string.Join(",", keys) : null,
                JsonDocument.Parse(body)));
        }

        var canned = _script.Count > 0 ? _script.Dequeue() : throw new InvalidOperationException("The simulated service has no answer left.");
        var response = new HttpResponseMessage((HttpStatusCode)canned.Status)
        {
            Content = new StringContent(canned.Body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in canned.Headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }
}

/// <summary>Stands in for DefaultAzureCredential. Hands out a fixed string and records the scopes asked for.</summary>
public sealed class SimulatedCredential : TokenCredential
{
    public List<string> ScopesRequested { get; } = [];

    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        lock (ScopesRequested)
        {
            ScopesRequested.AddRange(requestContext.Scopes);
        }

        return new AccessToken("simulated-entra-token", DateTimeOffset.UtcNow.AddHours(1));
    }

    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        new(GetToken(requestContext, cancellationToken));
}
