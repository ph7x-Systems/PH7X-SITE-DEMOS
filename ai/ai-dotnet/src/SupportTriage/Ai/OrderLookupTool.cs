using System.ComponentModel;
using Microsoft.Extensions.AI;
using SupportTriage.Domain;

namespace SupportTriage.Ai;

/// <summary>What the tool returns to the model. Outcome is one of found, not_found, invalid_order_number, unavailable.</summary>
public sealed record OrderLookup(
    string Outcome,
    string? OrderNumber = null,
    string? State = null,
    decimal? Total = null,
    string? Currency = null,
    DateOnly? DeliveredOn = null)
{
    public static OrderLookup Invalid() => new("invalid_order_number");
    public static OrderLookup NotFound(OrderNumber number) => new("not_found", number.Value);
    public static OrderLookup Unavailable(OrderNumber number) => new("unavailable", number.Value);
    public static OrderLookup Found(Order order) =>
        new("found", order.Number.Value, order.State.ToString(), order.Total, order.Currency, order.DeliveredOn);
}

#region order-tool
/// <summary>
/// The one tool the model may call. It reads; it never writes. Whose orders it reads is
/// fixed by the code that creates it, for the signed-in customer, and is not a parameter.
/// </summary>
public sealed class OrderLookupTool(IOrderStore store, CustomerId caller, TimeSpan timeout)
{
    public const string Name = "get_order_status";

    public AIFunction AsAIFunction() => AIFunctionFactory.Create(LookupAsync, new AIFunctionFactoryOptions
    {
        Name = Name,
        Description = "Reads the status of one of the signed-in customer's orders.",
    });

    private async Task<OrderLookup> LookupAsync(
        [Description("The order number, ORD- and six digits, for example ORD-104233.")] string orderNumber,
        CancellationToken cancellationToken)
    {
        // The argument was written by the model. Validate it like any other untrusted input.
        if (!OrderNumber.TryParse(orderNumber, out var number))
        {
            return OrderLookup.Invalid();
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            var order = await store.FindAsync(caller, number, deadline.Token);
            return order is null ? OrderLookup.NotFound(number) : OrderLookup.Found(order);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Our own timeout: tell the model the data is unavailable. The caller's
            // cancellation is not caught here, and ends the whole request.
            return OrderLookup.Unavailable(number);
        }
    }
}
#endregion
