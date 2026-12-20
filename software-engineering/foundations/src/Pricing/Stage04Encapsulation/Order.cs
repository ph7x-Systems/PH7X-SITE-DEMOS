namespace Pricing.Stage04Encapsulation;

// Data and the rules that keep it valid now live together. An Order or an OrderLine that
// exists is valid: there are no public setters, so no later code can make it invalid, and
// no later code has to check again.

#region stage04-order-line
public sealed class OrderLine
{
    public OrderLine(string sku, Money unitPrice, int quantity)
    {
        if (unitPrice < Money.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "A unit price cannot be negative.");
        }
        if (quantity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "A quantity is at least 1.");
        }

        Sku = sku;
        UnitPrice = unitPrice;
        Quantity = quantity;
    }

    public string Sku { get; }
    public Money UnitPrice { get; }
    public int Quantity { get; }
    public Money Total => UnitPrice * Quantity;
}
#endregion

#region stage04-order
public sealed class Order
{
    public const string WelcomeCoupon = "WELCOME10";

    private readonly List<OrderLine> _lines;

    public Order(IEnumerable<OrderLine> lines, CustomerTier tier, bool isFirstOrder, string? couponCode = null)
    {
        _lines = [.. lines];
        if (_lines.Count == 0)
        {
            throw new ArgumentException("An order needs at least one line.", nameof(lines));
        }
        if (!Enum.IsDefined(tier))
        {
            throw new ArgumentOutOfRangeException(nameof(tier), "Unknown customer tier.");
        }
        if (!string.IsNullOrEmpty(couponCode) && couponCode != WelcomeCoupon)
        {
            throw new ArgumentException("Unknown coupon.", nameof(couponCode));
        }

        Tier = tier;
        IsFirstOrder = isFirstOrder;
        CouponCode = string.IsNullOrEmpty(couponCode) ? null : couponCode;
    }

    public IReadOnlyList<OrderLine> Lines => _lines.AsReadOnly();
    public CustomerTier Tier { get; }
    public bool IsFirstOrder { get; }
    public string? CouponCode { get; }

    public Money Subtotal => _lines.Aggregate(Money.Zero, (sum, line) => sum + line.Total);
}
#endregion
