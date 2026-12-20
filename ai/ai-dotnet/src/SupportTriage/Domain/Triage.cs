using System.ComponentModel;

namespace SupportTriage.Domain;

public enum RequestKind { Refund, Delivery, Product, Account, Other }

#region triage-record
/// <summary>
/// What the model returns. It describes the request; it decides nothing. There is no field
/// for approving a refund, because the model is never the one who approves it.
/// </summary>
public sealed record TriageResult(
    [property: Description("What the customer wants.")]
    RequestKind Kind,
    [property: Description("The order number the customer refers to, ORD- and six digits, or null.")]
    string? OrderNumber,
    [property: Description("One or two plain sentences for the support agent.")]
    string Summary,
    [property: Description("True only if the customer explicitly asks to speak to a person.")]
    bool CustomerAskedForHuman);
#endregion

public enum Route { SelfServiceReturn, DeliveryStatusReply, HumanQueue }

public sealed record TriageDecision(Route Route, string Reason)
{
    public static TriageDecision Human(string reason) => new(Route.HumanQueue, reason);
}

#region support-policy
/// <summary>The rules that decide what happens. Plain code: reviewed, tested, the same on every run.</summary>
public sealed class SupportPolicy(TimeProvider clock)
{
    public const decimal SelfServiceLimit = 150.00m;
    public const int ReturnWindowDays = 30;

    /// <param name="triage">What the model understood.</param>
    /// <param name="order">The order as this code read it for this customer, or null.</param>
    public TriageDecision Decide(TriageResult triage, Order? order)
    {
        if (triage.CustomerAskedForHuman)
        {
            return TriageDecision.Human("The customer asked for a person.");
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return (triage.Kind, order) switch
        {
            (RequestKind.Refund, null) =>
                TriageDecision.Human("Refund request without an order of this customer."),
            (RequestKind.Refund, { State: not OrderState.Delivered } o) =>
                TriageDecision.Human($"Refund requested for an order that is {o.State}."),
            (RequestKind.Refund, { DeliveredOn: null }) =>
                TriageDecision.Human("Delivered, but without a delivery date to check the window against."),
            (RequestKind.Refund, { DeliveredOn: { } on }) when on.AddDays(ReturnWindowDays) < today =>
                TriageDecision.Human($"Delivered on {on:yyyy-MM-dd}: outside the {ReturnWindowDays}-day window."),
            (RequestKind.Refund, { Total: > SelfServiceLimit } o) =>
                TriageDecision.Human($"Total {o.Total} {o.Currency} is above the self-service limit."),
            (RequestKind.Refund, _) =>
                new(Route.SelfServiceReturn, "Delivered, inside the return window and under the limit."),
            (RequestKind.Delivery, { } o) =>
                new(Route.DeliveryStatusReply, $"Order {o.Number} is {o.State}."),
            _ => TriageDecision.Human($"{triage.Kind} requests go to a person."),
        };
    }
}
#endregion
