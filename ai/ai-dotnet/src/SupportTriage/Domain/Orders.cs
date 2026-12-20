namespace SupportTriage.Domain;

/// <summary>An order number as the shop prints it: "ORD-" and six digits.</summary>
public readonly record struct OrderNumber
{
    private OrderNumber(string value) => Value = value;

    public string Value { get; }

    /// <summary>Parses without a regular expression: the format is fixed, and the input is untrusted.</summary>
    public static bool TryParse(string? text, out OrderNumber number)
    {
        number = default;
        if (text is null || text.Length != 10 || !text.StartsWith("ORD-", StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = 4; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }

        number = new OrderNumber(text);
        return true;
    }

    public override string ToString() => Value;
}

public readonly record struct CustomerId(string Value)
{
    public override string ToString() => Value;
}

public enum OrderState { Processing, Shipped, Delivered, Cancelled }

public sealed record Order(
    OrderNumber Number,
    CustomerId Customer,
    OrderState State,
    decimal Total,
    string Currency,
    DateOnly? DeliveredOn);

public interface IOrderStore
{
    /// <summary>
    /// Returns the order only when it belongs to <paramref name="customer"/>. An order of another
    /// customer and an order that does not exist give the same answer, so nobody can probe for one.
    /// </summary>
    Task<Order?> FindAsync(CustomerId customer, OrderNumber number, CancellationToken cancellationToken);
}

public sealed class InMemoryOrderStore(IEnumerable<Order> orders, TimeSpan? latency = null) : IOrderStore
{
    private readonly Dictionary<OrderNumber, Order> _orders = orders.ToDictionary(o => o.Number);

    public async Task<Order?> FindAsync(CustomerId customer, OrderNumber number, CancellationToken cancellationToken)
    {
        if (latency is { } delay)
        {
            await Task.Delay(delay, cancellationToken);
        }

        return _orders.TryGetValue(number, out var order) && order.Customer == customer ? order : null;
    }

    /// <summary>The sample data the console app and the tests use, dated relative to <paramref name="today"/>.</summary>
    public static InMemoryOrderStore Sample(DateOnly today, TimeSpan? latency = null) => new(
    [
        new(Parse("ORD-104233"), SampleCustomers.Ana, OrderState.Delivered, 89.90m, "EUR", today.AddDays(-9)),
        new(Parse("ORD-104871"), SampleCustomers.Ana, OrderState.Shipped, 42.00m, "EUR", null),
        new(Parse("ORD-099120"), SampleCustomers.Ana, OrderState.Delivered, 480.00m, "EUR", today.AddDays(-12)),
        new(Parse("ORD-090001"), SampleCustomers.Ana, OrderState.Delivered, 35.00m, "EUR", today.AddDays(-75)),
        new(Parse("ORD-200001"), SampleCustomers.Bruno, OrderState.Delivered, 480.00m, "EUR", today.AddDays(-3)),
    ], latency);

    private static OrderNumber Parse(string text) =>
        OrderNumber.TryParse(text, out var number) ? number : throw new ArgumentException(text);
}

public static class SampleCustomers
{
    public static readonly CustomerId Ana = new("C-1001");
    public static readonly CustomerId Bruno = new("C-2002");
}
