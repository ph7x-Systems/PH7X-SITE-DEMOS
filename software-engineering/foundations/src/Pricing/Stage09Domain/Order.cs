namespace Pricing.Stage09Domain;

#region stage09-order-line
public enum CustomerTier { Standard, Silver, Gold }

public sealed record OrderLine
{
    public OrderLine(string sku, Money unitPrice, Quantity quantity)
    {
        if (unitPrice < Money.Zero)
        {
            throw new DomainException("A unit price cannot be negative.");
        }

        Sku = sku;
        UnitPrice = unitPrice;
        Quantity = quantity;
    }

    public string Sku { get; }
    public Money UnitPrice { get; }
    public Quantity Quantity { get; }
    public Money Total => UnitPrice.Times(Quantity);
}
#endregion

#region stage09-order-aggregate
// The aggregate root. Lines are reached only through the order, and the order is the
// only thing that can be asked for a price, so no caller can price half an order or
// skip the cap.
public sealed class Order
{
    private readonly List<OrderLine> _lines;

    private Order(List<OrderLine> lines, CustomerTier tier, bool isFirstOrder, Coupon? coupon)
    {
        _lines = lines;
        Tier = tier;
        IsFirstOrder = isFirstOrder;
        Coupon = coupon;
    }

    public static Order Place(
        IEnumerable<OrderLine> lines, CustomerTier tier, bool isFirstOrder, Coupon? coupon = null)
    {
        List<OrderLine> placed = [.. lines];
        if (placed.Count == 0) throw new DomainException("An order needs at least one line.");
        if (!Enum.IsDefined(tier)) throw new DomainException("Unknown customer tier.");
        return new Order(placed, tier, isFirstOrder, coupon);
    }

    public IReadOnlyList<OrderLine> Lines => _lines.AsReadOnly();
    public CustomerTier Tier { get; }
    public bool IsFirstOrder { get; }
    public Coupon? Coupon { get; }

    public Money Subtotal => _lines.Aggregate(Money.Zero, (sum, line) => sum + line.Total);
    #endregion

    #region stage09-order-price
    public Quote Price(DiscountPolicy discounts, Percentage taxRate)
    {
        IReadOnlyList<Discount> granted = discounts.DiscountsFor(this);
        Money requested = granted.Aggregate(Money.Zero, (sum, discount) => sum + discount.Amount);

        Money discount = DiscountCap.Apply(Subtotal, requested);
        Money afterDiscount = Subtotal - discount;
        Money shipping = ShippingRule.For(afterDiscount);
        Money tax = taxRate.AppliedTo(afterDiscount + shipping);
        Money total = (afterDiscount + shipping + tax).Rounded();

        return new Quote(Subtotal, granted, discount, shipping, tax, total);
    }
    #endregion
}

#region stage09-quote
public sealed record Discount(string Name, Money Amount);

public sealed record Quote(
    Money Subtotal,
    IReadOnlyList<Discount> Discounts,
    Money TotalDiscount,
    Money Shipping,
    Money Tax,
    Money Total);
#endregion
