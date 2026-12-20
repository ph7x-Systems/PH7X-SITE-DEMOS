namespace Pricing.Stage02NamedFunctions;

// The same logic, cut where the rules are. Each function has a name that says what it
// decides, so the top routine reads as the list of rules. The literals are still spread
// across the file, and every rule still lives in this one class.
public static class OrderPricing
{
    #region stage02-price
    public static PriceBreakdown Price(OrderData order, decimal taxRate = 0.23m)
    {
        Validate(order, taxRate);

        decimal subtotal = Subtotal(order);
        decimal volume = VolumeDiscount(subtotal);
        decimal loyalty = LoyaltyDiscount(order.Tier, subtotal);
        decimal coupon = CouponDiscount(order.CouponCode, order.IsFirstOrder, subtotal);
        decimal discount = CapDiscount(volume + loyalty + coupon, subtotal);
        decimal shipping = Shipping(subtotal - discount);
        decimal tax = Tax(subtotal - discount + shipping, taxRate);
        decimal total = RoundMoney(subtotal - discount + shipping + tax);

        return new PriceBreakdown(
            subtotal,
            [new("volume", volume), new("loyalty", loyalty), new("coupon", coupon)],
            discount, shipping, tax, total);
    }
    #endregion

    #region stage02-validate
    private static void Validate(OrderData order, decimal taxRate)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Lines.Count == 0)
        {
            throw new ArgumentException("An order needs at least one line.", nameof(order));
        }
        if (order.Lines.Any(line => line.Quantity < 1))
        {
            throw new ArgumentException("A quantity is at least 1.", nameof(order));
        }
        if (order.Lines.Any(line => line.UnitPrice < 0m))
        {
            throw new ArgumentException("A unit price cannot be negative.", nameof(order));
        }
        if (taxRate < 0m || taxRate > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "The tax rate lies between 0 and 1.");
        }
    }
    #endregion

    #region stage02-discounts
    private static decimal Subtotal(OrderData order) =>
        order.Lines.Sum(line => line.UnitPrice * line.Quantity);

    private static decimal VolumeDiscount(decimal subtotal)
    {
        if (subtotal >= 5000m) return RoundMoney(subtotal * 0.10m);
        if (subtotal >= 1000m) return RoundMoney(subtotal * 0.05m);
        return 0m;
    }

    private static decimal LoyaltyDiscount(CustomerTier tier, decimal subtotal) => tier switch
    {
        CustomerTier.Standard => 0m,
        CustomerTier.Silver => RoundMoney(subtotal * 0.03m),
        CustomerTier.Gold => RoundMoney(subtotal * 0.07m),
        _ => throw new ArgumentOutOfRangeException(nameof(tier), "Unknown customer tier."),
    };

    private static decimal CouponDiscount(string? couponCode, bool isFirstOrder, decimal subtotal)
    {
        if (string.IsNullOrEmpty(couponCode)) return 0m;
        if (couponCode != "WELCOME10") throw new ArgumentException("Unknown coupon.", nameof(couponCode));
        return isFirstOrder ? RoundMoney(subtotal * 0.10m) : 0m;
    }

    private static decimal CapDiscount(decimal discount, decimal subtotal) =>
        Math.Min(discount, RoundMoney(subtotal * 0.20m));
    #endregion

    #region stage02-totals
    private static decimal Shipping(decimal subtotalAfterDiscount) =>
        subtotalAfterDiscount >= 200m ? 0m : 7.50m;

    private static decimal Tax(decimal taxable, decimal taxRate) =>
        RoundMoney(taxable * taxRate);

    private static decimal RoundMoney(decimal amount) =>
        Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    #endregion
}
