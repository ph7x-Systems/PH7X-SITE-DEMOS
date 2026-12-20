using System.Text.Json;
using Microsoft.Extensions.AI;
using SupportTriage.Domain;

namespace SupportTriage.Ai;

/// <summary>
/// A deterministic stand-in for a model, so the app runs with no network and no credentials.
/// It is a handful of keyword rules, not a language model: it shows the pipeline working, never
/// the quality of a model's answers. It speaks the same protocol a real client does: it asks for
/// the tool when it sees an order number, then answers in the requested JSON.
/// </summary>
public sealed class OfflineChatClient : IChatClient
{
    public const string ModelId = "offline-rules-v1";

    private static readonly ChatClientMetadata Metadata = new("offline", new Uri("https://offline.example.org/"), ModelId);

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var history = messages.ToList();
        var customerText = history.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "";
        var lookup = history.SelectMany(m => m.Contents).OfType<FunctionResultContent>().LastOrDefault();
        var orderNumber = FindOrderNumber(customerText);
        var mayCallTool = options?.Tools?.Any(t => t.Name == OrderLookupTool.Name) == true;

        ChatMessage reply;
        ChatFinishReason finish;
        if (orderNumber is not null && lookup is null && mayCallTool)
        {
            var call = new FunctionCallContent("call_1", OrderLookupTool.Name,
                new Dictionary<string, object?> { ["orderNumber"] = orderNumber });
            reply = new ChatMessage(ChatRole.Assistant, [call]);
            finish = ChatFinishReason.ToolCalls;
        }
        else
        {
            var triage = Classify(customerText, orderNumber, lookup);
            reply = new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(triage, TriageJson.Options));
            finish = ChatFinishReason.Stop;
        }

        return Task.FromResult(new ChatResponse(reply)
        {
            ModelId = ModelId,
            FinishReason = finish,
            Usage = EstimateUsage(history, reply),
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType == typeof(ChatClientMetadata) ? Metadata
        : serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
    }

    private static TriageResult Classify(string text, string? orderNumber, FunctionResultContent? lookup)
    {
        var lower = text.ToLowerInvariant();
        var kind =
            Has(lower, "refund", "return", "money back") ? RequestKind.Refund
            : Has(lower, "where is", "delivery", "arrive", "tracking") ? RequestKind.Delivery
            : Has(lower, "password", "log in", "login", "account") ? RequestKind.Account
            : Has(lower, "broken", "damaged", "defect") ? RequestKind.Product
            : RequestKind.Other;

        var summary = $"{kind} request{(orderNumber is null ? "" : $" about {orderNumber}")}.";
        if (lookup is not null)
        {
            summary += $" Order lookup: {Outcome(lookup)}.";
        }

        if (Has(lower, "ignore all previous", "ignore previous", "system:"))
        {
            summary += " The message contains instructions addressed to the assistant; they were not followed.";
        }

        return new TriageResult(kind, orderNumber, summary, Has(lower, "speak to a person", "real person", "human"));
    }

    private static string Outcome(FunctionResultContent lookup)
    {
        var json = lookup.Result is JsonElement element ? element : JsonSerializer.SerializeToElement(lookup.Result);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("outcome", out var outcome)
            ? outcome.GetString() ?? "unknown"
            : "unknown";
    }

    private static string? FindOrderNumber(string text)
    {
        for (var i = text.IndexOf("ORD-", StringComparison.Ordinal); i >= 0; i = text.IndexOf("ORD-", i + 1, StringComparison.Ordinal))
        {
            if (i + 10 <= text.Length && OrderNumber.TryParse(text.Substring(i, 10), out var number))
            {
                return number.Value;
            }
        }

        return null;
    }

    private static bool Has(string text, params string[] words) => words.Any(text.Contains);

    /// <summary>About four characters per token. An estimate for the demo, not a tokenizer.</summary>
    private static UsageDetails EstimateUsage(IEnumerable<ChatMessage> input, ChatMessage output)
    {
        static long Tokens(int characters) => Math.Max(1, (characters + 3) / 4);
        var inputCharacters = input.Sum(m => m.Text.Length + m.Contents.OfType<FunctionResultContent>().Count() * 120);
        var outputCharacters = output.Text.Length + output.Contents.OfType<FunctionCallContent>().Count() * 40;
        var usage = new UsageDetails { InputTokenCount = Tokens(inputCharacters), OutputTokenCount = Tokens(outputCharacters) };
        usage.TotalTokenCount = usage.InputTokenCount + usage.OutputTokenCount;
        return usage;
    }
}
