namespace Pricing.Stage08Refactoring;

// LegacyPricing after refactoring. The steps from one to the other, each of them small,
// each changing no behaviour, each to be followed by a run of the characterisation tests:
//
//   1. Rename                  o, r, s, d1, sh, tx become order, taxRate, subtotal, ...
//   2. Extract Function        the repeated Math.Round call becomes RoundMoney
//   3. Replace Magic Number    1000, 0.05, 200, 7.50 and the rest become named constants
//   4. Merge duplicate loops   the validating loop and the summing loop become Subtotal
//   5. Extract Function        one function for each discount, for the cap and for shipping
//   6. Consolidate duplicates  the two branches of the flag shared the shipping rule
//   7. Remove Flag Argument    Calc(o, r, false) becomes PriceBeforeTax(order)
//
// The destination looks like Stage 02 with the constants of Stage 03. That is the
// expected result: refactoring moves code towards a design, it does not invent one.
public sealed class RefactoredPricing
{
    #region stage08-refactored-constants
    private const decimal SmallVolumeFrom = 1000m, SmallVolumeRate = 0.05m;
    private const decimal LargeVolumeFrom = 5000m, LargeVolumeRate = 0.10m;
    private const decimal SilverRate = 0.03m, GoldRate = 0.07m;
    private const string WelcomeCoupon = "WELCOME10";
    private const decimal WelcomeRate = 0.10m;
    private const decimal DiscountCapRate = 0.20m;
    private const decimal ShippingFee = 7.50m, FreeShippingFrom = 200m;
    #endregion

    #region stage08-refactored-price
    public PriceBreakdown Price(OrderData order, decimal taxRate = 0.23m)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (taxRate < 0m || taxRate > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "The tax rate lies between 0 and 1.");
        }

        decimal subtotal = Subtotal(order);
        decimal volume = VolumeDiscount(subtotal);
        decimal loyalty = LoyaltyDiscount(order.Tier, subtotal);
        decimal coupon = CouponDiscount(order, subtotal);
        decimal discount = CapDiscount(volume + loyalty + coupon, subtotal);
        decimal shipping = Shipping(subtotal - discount);
        decimal tax = RoundMoney((subtotal - discount + shipping) * taxRate);
        decimal total = RoundMoney(subtotal - discount + shipping + tax);

        return new PriceBreakdown(
            subtotal,
            [new("volume", volume), new("loyalty", loyalty), new("coupon", coupon)],
            discount, shipping, tax, total);
    }

    // Step 7: the flag is gone. A price before tax is a price at a tax rate of zero.
    public PriceBreakdown PriceBeforeTax(OrderData order) => Price(order, taxRate: 0m);
    #endregion

    #region stage08-refactored-subtotal
    private static decimal Subtotal(OrderData order)
    {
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
    #endregion

    #region stage08-refactored-discounts
    private static decimal VolumeDiscount(decimal subtotal)
    {
        if (subtotal >= LargeVolumeFrom) return RoundMoney(subtotal * LargeVolumeRate);
        if (subtotal >= SmallVolumeFrom) return RoundMoney(subtotal * SmallVolumeRate);
        return 0m;
    }

    private static decimal LoyaltyDiscount(CustomerTier tier, decimal subtotal) => tier switch
    {
        CustomerTier.Standard => 0m,
        CustomerTier.Silver => RoundMoney(subtotal * SilverRate),
        CustomerTier.Gold => RoundMoney(subtotal * GoldRate),
        _ => throw new ArgumentOutOfRangeException(nameof(tier), "Unknown customer tier."),
    };

    private static decimal CouponDiscount(OrderData order, decimal subtotal)
    {
        if (string.IsNullOrEmpty(order.CouponCode)) return 0m;
        if (order.CouponCode != WelcomeCoupon) throw new ArgumentException("Unknown coupon.", nameof(order));
        return order.IsFirstOrder ? RoundMoney(subtotal * WelcomeRate) : 0m;
    }

    private static decimal CapDiscount(decimal discount, decimal subtotal) =>
        Math.Min(discount, RoundMoney(subtotal * DiscountCapRate));
    #endregion

    #region stage08-refactored-totals
    private static decimal Shipping(decimal subtotalAfterDiscount) =>
        subtotalAfterDiscount >= FreeShippingFrom ? 0m : ShippingFee;

    private static decimal RoundMoney(decimal amount) =>
        Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    #endregion
}
