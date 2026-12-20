using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage.Tests;

[CollectionDefinition("telemetry", DisableParallelization = true)]
public sealed class TelemetryCollection;

public sealed class PipelineTests
{
    private const string AnaAsksForARefund = "Hi, I would like to return ORD-104233. Can I get my money back?";

    #region test-tool-round-trip
    [Fact]
    public async Task A_tool_call_runs_for_the_signed_in_customer_and_code_decides()
    {
        var model = new ScriptedChatClient()
            .Then(Reply.LookUp("ORD-104233"))
            .Then(messages => Reply.Triage(RequestKind.Refund, "ORD-104233",
                $"Wants a refund. Lookup: {Reply.LastLookupOutcome(messages)}."));

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);

        Assert.Equal(2, model.Calls.Count);
        Assert.Equal("found", Reply.LastLookupOutcome(model.Calls[1].Messages));
        Assert.Equal(Route.SelfServiceReturn, outcome.Decision.Route);
    }
    #endregion

    [Fact]
    public async Task The_request_offers_the_tool_and_a_json_schema_for_the_record()
    {
        var model = new ScriptedChatClient().Then(Reply.Triage(RequestKind.Other, null));

        await Build.Service(model).TriageAsync(SampleCustomers.Ana, "Hello there.", default);

        var options = model.Calls[0].Options!;
        Assert.Equal(new[] { OrderLookupTool.Name }, options.Tools!.Select(t => t.Name));
        var format = Assert.IsType<ChatResponseFormatJson>(options.ResponseFormat);
        var schema = format.Schema!.Value.GetRawText();
        foreach (var expected in new[] { "\"kind\"", "\"orderNumber\"", "\"summary\"", "\"customerAskedForHuman\"", "\"Refund\"" })
        {
            Assert.Contains(expected, schema);
        }
    }

    [Fact]
    public async Task Usage_is_summed_across_the_calls_of_the_tool_loop()
    {
        var model = new ScriptedChatClient()
            .Then(Reply.LookUp("ORD-104233"))
            .Then(Reply.Triage(RequestKind.Refund, "ORD-104233"));

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);

        Assert.Equal(200, outcome.Usage!.InputTokenCount);
        Assert.Equal(40, outcome.Usage!.OutputTokenCount);
    }

    [Fact]
    public async Task The_tool_loop_stops_at_its_ceiling_and_a_person_takes_over()
    {
        var model = new ScriptedChatClient { Otherwise = (_, _, _) => Task.FromResult(Reply.LookUp("ORD-104233")) };
        var store = new CountingOrderStore(InMemoryOrderStore.Sample(new FixedClock().Today));

        var outcome = await Build.Service(model, orders: store).TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);

        Assert.Equal(5, model.Calls.Count);                  // four rounds with the tool, then one more call
        Assert.Equal(4, store.Reads);                         // the tool ran four times, never a fifth
        Assert.Empty(model.Calls[^1].Options?.Tools ?? []);   // the last call offered no tool
        Assert.Equal(Route.HumanQueue, outcome.Decision.Route);
    }

    [Fact]
    public async Task An_identical_request_is_answered_from_the_cache()
    {
        var model = new ScriptedChatClient { Otherwise = (_, _, _) => Task.FromResult(Reply.Triage(RequestKind.Account, null)) };
        var service = Build.Service(model);

        await service.TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);
        await service.TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);

        Assert.Single(model.Calls);
    }

    #region test-cache-placement
    /// <summary>A model whose answer depends on the tool result it was given.</summary>
    private static ScriptedChatClient EchoesTheLookup() => new()
    {
        Otherwise = (messages, _, _) => Task.FromResult(Reply.LastLookupOutcome(messages) is { } outcome
            ? Reply.Triage(RequestKind.Refund, "ORD-104233", $"Lookup said {outcome}.")
            : Reply.LookUp("ORD-104233")),
    };

    [Fact]
    public async Task The_cache_never_serves_one_customers_tool_result_to_another()
    {
        var model = EchoesTheLookup();
        var service = Build.Service(model);

        var ana = await service.TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);
        var bruno = await service.TriageAsync(SampleCustomers.Bruno, AnaAsksForARefund, default);

        Assert.Equal("Lookup said found.", ana.Triage!.Summary);
        Assert.Equal("Lookup said not_found.", bruno.Triage!.Summary);
        Assert.Equal(3, model.Calls.Count); // Bruno's first call came from the cache, his second could not
    }

    [Fact]
    public async Task A_cache_above_the_tool_loop_would_serve_one_customers_data_to_another()
    {
        var model = EchoesTheLookup();
        var wrongOrder = model.AsBuilder()
            .UseDistributedCache(Build.Cache())   // above the loop: the key is only the customer's text
            .UseFunctionInvocation()
            .Build();
        var clock = new FixedClock();
        var service = new TriageService(wrongOrder, InMemoryOrderStore.Sample(clock.Today), new SupportPolicy(clock));

        await service.TriageAsync(SampleCustomers.Ana, AnaAsksForARefund, default);
        var bruno = await service.TriageAsync(SampleCustomers.Bruno, AnaAsksForARefund, default);

        Assert.Equal("Lookup said found.", bruno.Triage!.Summary); // Ana's order status, shown to Bruno
    }
    #endregion
}

[Collection("telemetry")]
public sealed class TelemetryTests
{
    private static string Tag(Activity span, string name) => span.GetTagItem(name)?.ToString() ?? "";

    [Fact]
    public async Task Each_model_call_is_a_chat_span_with_token_usage_and_no_message_content()
    {
        using var capture = new TelemetryCapture(TriageTelemetry.GenAiSourceName);
        var model = new ScriptedChatClient().Then(Reply.Triage(RequestKind.Account, null));

        await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);

        var chat = Assert.Single(capture.SpansOf(TriageTelemetry.GenAiSourceName), s => Tag(s, "gen_ai.operation.name") == "chat");
        Assert.Equal("100", Tag(chat, "gen_ai.usage.input_tokens"));
        Assert.Equal("20", Tag(chat, "gen_ai.usage.output_tokens"));
        Assert.DoesNotContain(chat.TagObjects, t => t.Key is "gen_ai.input.messages" or "gen_ai.output.messages");
    }

    [Fact]
    public async Task The_tool_call_is_a_span_of_its_own()
    {
        using var capture = new TelemetryCapture(TriageTelemetry.GenAiSourceName);
        var model = new ScriptedChatClient()
            .Then(Reply.LookUp("ORD-104233"))
            .Then(Reply.Triage(RequestKind.Refund, "ORD-104233"));

        await Build.Service(model).TriageAsync(SampleCustomers.Ana, "Refund ORD-104233 please.", default);

        var spans = capture.SpansOf(TriageTelemetry.GenAiSourceName);
        var tool = Assert.Single(spans, s => Tag(s, "gen_ai.operation.name") == "execute_tool");
        Assert.Equal(OrderLookupTool.Name, Tag(tool, "gen_ai.tool.name"));
        Assert.Equal(2, spans.Count(s => Tag(s, "gen_ai.operation.name") == "chat"));
    }

    [Fact]
    public async Task A_cached_answer_reaches_no_service_and_writes_no_chat_span()
    {
        using var capture = new TelemetryCapture(TriageTelemetry.GenAiSourceName);
        var model = new ScriptedChatClient { Otherwise = (_, _, _) => Task.FromResult(Reply.Triage(RequestKind.Account, null)) };
        var service = Build.Service(model);

        await service.TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);
        await service.TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);

        Assert.Single(capture.SpansOf(TriageTelemetry.GenAiSourceName), s => Tag(s, "gen_ai.operation.name") == "chat");
    }

    [Fact]
    public async Task A_throttled_attempt_and_its_retry_are_two_spans_and_the_first_is_an_error()
    {
        using var capture = new TelemetryCapture(TriageTelemetry.GenAiSourceName);
        var model = new ScriptedChatClient()
            .ThenThrow(Failures.Http(429, null, ("Retry-After", "0")))
            .Then(Reply.Triage(RequestKind.Account, null));

        var outcome = await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);

        var chats = capture.SpansOf(TriageTelemetry.GenAiSourceName).Where(s => Tag(s, "gen_ai.operation.name") == "chat").ToList();
        Assert.Equal(2, chats.Count);
        Assert.Equal(ActivityStatusCode.Error, chats[0].Status);
        Assert.NotEqual(ActivityStatusCode.Error, chats[1].Status);
        Assert.Equal(Route.HumanQueue, outcome.Decision.Route); // Account requests go to a person
    }

    [Fact]
    public async Task Token_usage_is_a_metric_split_into_input_and_output()
    {
        using var capture = new TelemetryCapture(TriageTelemetry.GenAiSourceName);
        var modelId = $"scripted-{Guid.NewGuid():N}";
        var model = new ScriptedChatClient(modelId).Then(Reply.Triage(RequestKind.Account, null));

        await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);

        var tokens = capture.Measurements
            .Where(m => m.Instrument == "gen_ai.client.token.usage" && Equals(m.Tags.GetValueOrDefault("gen_ai.request.model"), modelId))
            .ToDictionary(m => m.Tags["gen_ai.token.type"]!.ToString()!, m => m.Value);
        Assert.Equal(100, tokens["input"]);
        Assert.Equal(20, tokens["output"]);
    }

    [Fact]
    public async Task The_decision_is_counted_by_route()
    {
        using var capture = new TelemetryCapture(TriageTelemetry.SourceName);
        var model = new ScriptedChatClient().Then(Reply.Triage(RequestKind.Account, null));

        await Build.Service(model).TriageAsync(SampleCustomers.Ana, "I cannot log in to my account.", default);

        Assert.Contains(capture.Measurements, m => m.Instrument == "support_triage.decisions"
            && Equals(m.Tags.GetValueOrDefault("support_triage.route"), nameof(Route.HumanQueue)));
    }
}
