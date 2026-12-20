namespace Pricing.Stage03Modules;

// Information hiding: each module owns one decision that is likely to change and shows
// the rest of the program a few functions. A change to the rounding rule, the discount
// table or the shipping fee has one place to go; the tax base stays with the orchestrator.

#region stage03-rounding-module
// Hides: how a money amount is rounded.
public static class Rounding
{
    public static decimal Money(decimal amount) =>
        Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
#endregion

#region stage03-subtotal-module
// Hides: what a valid line is and how lines add up.
public static class Subtotals
{
    public static decimal Of(OrderData order)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Lines.Count == 0)
        {
            throw new ArgumentException("An order needs at least one line.", nameof(order));
        }

        decimal subtotal = 0m;
        foreach (OrderLineData line in order.Lines)
        {
            if (line.Quantity < 1) throw new ArgumentException("A quantity is at least 1.", nameof(order));
            if (line.UnitPrice < 0m) throw new ArgumentException("A unit price cannot be negative.", nameof(order));
            subtotal += line.UnitPrice * line.Quantity;
        }
        return subtotal;
    }
}
#endregion

#region stage03-discount-module
// Hides: which discounts exist, their rates and thresholds, and the cap.
public static class Discounts
{
    private const decimal SmallVolumeFrom = 1000m, SmallVolumeRate = 0.05m;
    private const decimal LargeVolumeFrom = 5000m, LargeVolumeRate = 0.10m;
    private const decimal SilverRate = 0.03m, GoldRate = 0.07m;
    private const string WelcomeCoupon = "WELCOME10";
    private const decimal WelcomeRate = 0.10m;
    private const decimal CapRate = 0.20m;

    public static IReadOnlyList<DiscountLine> For(OrderData order, decimal subtotal) =>
    [
        new("volume", Rounding.Money(subtotal * VolumeRate(subtotal))),
        new("loyalty", Rounding.Money(subtotal * LoyaltyRate(order.Tier))),
        new("coupon", Rounding.Money(subtotal * CouponRate(order.CouponCode, order.IsFirstOrder))),
    ];

    public static decimal Capped(IReadOnlyList<DiscountLine> discounts, decimal subtotal) =>
        Math.Min(discounts.Sum(discount => discount.Amount), Rounding.Money(subtotal * CapRate));

    private static decimal VolumeRate(decimal subtotal) =>
        subtotal >= LargeVolumeFrom ? LargeVolumeRate
        : subtotal >= SmallVolumeFrom ? SmallVolumeRate
        : 0m;

    private static decimal LoyaltyRate(CustomerTier tier) => tier switch
    {
        CustomerTier.Standard => 0m,
        CustomerTier.Silver => SilverRate,
        CustomerTier.Gold => GoldRate,
        _ => throw new ArgumentOutOfRangeException(nameof(tier), "Unknown customer tier."),
    };

    private static decimal CouponRate(string? couponCode, bool isFirstOrder)
    {
        if (string.IsNullOrEmpty(couponCode)) return 0m;
        if (couponCode != WelcomeCoupon) throw new ArgumentException("Unknown coupon.", nameof(couponCode));
        return isFirstOrder ? WelcomeRate : 0m;
    }
}
#endregion

#region stage03-shipping-module
// Hides: what shipping costs and when it is free.
public static class Shipping
{
    private const decimal Fee = 7.50m;
    private const decimal FreeFrom = 200m;

    public static decimal For(decimal subtotalAfterDiscount) =>
        subtotalAfterDiscount >= FreeFrom ? 0m : Fee;
}
#endregion

#region stage03-tax-module
// Hides: which rates are acceptable and how tax is derived from the taxable amount.
public static class Tax
{
    public static decimal On(decimal taxable, decimal rate)
    {
        if (rate < 0m || rate > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), "The tax rate lies between 0 and 1.");
        }
        return Rounding.Money(taxable * rate);
    }
}
#endregion

#region stage03-price
// The only code that knows the order of the steps. It knows none of the numbers.
public static class OrderPricing
{
    public static PriceBreakdown Price(OrderData order, decimal taxRate = 0.23m)
    {
        decimal subtotal = Subtotals.Of(order);
        IReadOnlyList<DiscountLine> discounts = Discounts.For(order, subtotal);
        decimal discount = Discounts.Capped(discounts, subtotal);
        decimal shipping = Shipping.For(subtotal - discount);
        decimal tax = Tax.On(subtotal - discount + shipping, taxRate);
        decimal total = Rounding.Money(subtotal - discount + shipping + tax);

        return new PriceBreakdown(subtotal, discounts, discount, shipping, tax, total);
    }
}
#endregion
