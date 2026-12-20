namespace Patterns.Creational.Builder;

// The problem: an order has too many parts for one constructor call to stay readable,
// so it is assembled a part at a time and checked once, at the end.

public sealed record Line(string Sku, decimal UnitPrice, int Quantity);
public sealed record Order(IReadOnlyList<Line> Lines, string Tier, string? Coupon);

#region pattern-builder
public sealed class OrderBuilder
{
    private readonly List<Line> _lines = [];
    private string _tier = "Standard";
    private string? _coupon;

    public OrderBuilder AddLine(string sku, decimal unitPrice, int quantity = 1)
    {
        _lines.Add(new Line(sku, unitPrice, quantity));
        return this;
    }

    public OrderBuilder ForTier(string tier)
    {
        _tier = tier;
        return this;
    }

    public OrderBuilder WithCoupon(string coupon)
    {
        _coupon = coupon;
        return this;
    }

    public Order Build() =>
        _lines.Count == 0
            ? throw new InvalidOperationException("An order needs at least one line.")
            : new Order([.. _lines], _tier, _coupon);
}
#endregion

#region pattern-builder-modern
// Object initialisers with required members: the compiler refuses an incomplete object,
// and optional parts have defaults. Keep the builder when construction really is
// stepwise, or when a rule spans several parts and must be checked at the end.
public sealed class OrderDraft
{
    public required IReadOnlyList<Line> Lines { get; init; }
    public string Tier { get; init; } = "Standard";
    public string? Coupon { get; init; }
}
#endregion
