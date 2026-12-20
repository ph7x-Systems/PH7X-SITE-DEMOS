using System.ClientModel;
using Microsoft.Extensions.AI;
using SupportTriage.Ai;
using SupportTriage.Domain;

namespace SupportTriage;

public sealed record TriageOptions
{
    /// <summary>The whole request, tool calls and retries included. When it passes, a person takes over.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(45);

    /// <summary>One order lookup.</summary>
    public TimeSpan ToolTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>A ceiling on the answer. Reasoning models spend part of it before they write, so leave room.</summary>
    public int MaxOutputTokens { get; init; } = 1000;
}

/// <summary>What happened to one message: the decision, what the model understood, and what it cost in tokens.</summary>
public sealed record TriageOutcome(TriageDecision Decision, TriageResult? Triage, Order? Order, UsageDetails? Usage);

public sealed class TriageService(IChatClient chat, IOrderStore orders, SupportPolicy policy, TriageOptions? options = null)
{
    private readonly TriageOptions _options = options ?? new TriageOptions();

    #region triage-service
    public async Task<TriageOutcome> TriageAsync(CustomerId customer, string message, CancellationToken cancellationToken)
    {
        using var activity = TriageTelemetry.Source.StartActivity("support_triage.triage");
        if (string.IsNullOrWhiteSpace(message) || message.Length > TriagePrompt.MaxMessageLength)
        {
            return Record(new(TriageDecision.Human("Empty or too long to send to a model."), null, null, null));
        }

        // The deadline is ours: when it passes, a person takes over. The caller's own
        // cancellation is not ours to absorb, and propagates.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_options.Timeout);

        var tool = new OrderLookupTool(orders, customer, _options.ToolTimeout);
        var chatOptions = new ChatOptions { Tools = [tool.AsAIFunction()], MaxOutputTokens = _options.MaxOutputTokens };

        try
        {
            var response = await chat.GetResponseAsync<TriageResult>(
                TriagePrompt.Build(message), TriageJson.Options, chatOptions,
                useJsonSchemaResponseFormat: true, deadline.Token);

            var parsed = TriageParser.Validate(response);
            if (parsed.Triage is not { } triage)
            {
                return Record(new(TriageDecision.Human($"Model output rejected: {parsed.Rejection}."), null, null, response.Usage));
            }

            // The model named an order. This code reads it again, for this customer, and decides.
            // Nothing the model wrote, and nothing a tool told the model, is taken as a fact here.
            var order = OrderNumber.TryParse(triage.OrderNumber, out var number)
                ? await orders.FindAsync(customer, number, deadline.Token)
                : null;
            return Record(new(policy.Decide(triage, order), triage, order, response.Usage));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Record(new(TriageDecision.Human("The request did not finish within its deadline."), null, null, null));
        }
        catch (Exception e) when (e is ModelBusyException or ClientResultException or HttpRequestException)
        {
            return Record(new(TriageDecision.Human($"A service call failed: {e.GetType().Name}."), null, null, null));
        }

        TriageOutcome Record(TriageOutcome outcome)
        {
            activity?.SetTag("support_triage.route", outcome.Decision.Route.ToString());
            TriageTelemetry.Decisions.Add(1, new KeyValuePair<string, object?>("support_triage.route", outcome.Decision.Route.ToString()));
            return outcome;
        }
    }
    #endregion
}

/// <summary>Turns token counts into money with prices you configure. No price is built in: they change.</summary>
public sealed record TokenPrices(decimal InputPerMillion, decimal OutputPerMillion, string Currency)
{
    public decimal? Estimate(UsageDetails? usage) =>
        usage is { InputTokenCount: { } input, OutputTokenCount: { } output }
            ? (input * InputPerMillion + output * OutputPerMillion) / 1_000_000m
            : null;
}
