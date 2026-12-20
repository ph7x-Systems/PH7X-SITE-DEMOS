namespace Pricing.Stage00Unstructured;

// A MODERN RECONSTRUCTION of unstructured code, not a historical artefact. It is written
// in today's C# with the habits of a language that had only labels, jumps and flags: one
// routine, no helpers, and control that moves by goto. It computes the rules correctly;
// the point is how hard that is to see.
public static class UnstructuredPricing
{
    public static PriceBreakdown Price(OrderData order, decimal taxRate = 0.23m)
    {
        #region stage00-input
        decimal subtotal = 0m, volume = 0m, loyalty = 0m, coupon = 0m;
        decimal discount, cap, shipping, tax, total;
        int i = 0;
        bool bad = false;

        if (order == null) goto Reject;
        if (order.Lines.Count == 0) goto Reject;
        if (taxRate < 0m) goto Reject;
        if (taxRate > 1m) goto Reject;
    NextLine:
        if (order.Lines[i].Quantity < 1) bad = true;
        if (order.Lines[i].UnitPrice < 0m) bad = true;
        subtotal = subtotal + order.Lines[i].UnitPrice * order.Lines[i].Quantity;
        i = i + 1;
        if (i < order.Lines.Count) goto NextLine;
        if (bad) goto Reject;
        #endregion

        #region stage00-discounts
        if (subtotal < 1000m) goto Loyalty;
        if (subtotal < 5000m) goto SmallVolume;
        volume = Math.Round(subtotal * 0.10m, 2, MidpointRounding.AwayFromZero);
        goto Loyalty;
    SmallVolume:
        volume = Math.Round(subtotal * 0.05m, 2, MidpointRounding.AwayFromZero);
    Loyalty:
        if (order.Tier == CustomerTier.Standard) goto Coupon;
        if (order.Tier == CustomerTier.Silver) goto Silver;
        if (order.Tier == CustomerTier.Gold) goto Gold;
        goto Reject;
    Silver:
        loyalty = Math.Round(subtotal * 0.03m, 2, MidpointRounding.AwayFromZero);
        goto Coupon;
    Gold:
        loyalty = Math.Round(subtotal * 0.07m, 2, MidpointRounding.AwayFromZero);
    Coupon:
        if (order.CouponCode == null) goto Cap;
        if (order.CouponCode == "") goto Cap;
        if (order.CouponCode != "WELCOME10") goto Reject;
        if (!order.IsFirstOrder) goto Cap;
        coupon = Math.Round(subtotal * 0.10m, 2, MidpointRounding.AwayFromZero);
        #endregion

        #region stage00-totals
    Cap:
        discount = volume + loyalty + coupon;
        cap = Math.Round(subtotal * 0.20m, 2, MidpointRounding.AwayFromZero);
        if (discount <= cap) goto Shipping;
        discount = cap;
    Shipping:
        shipping = 7.50m;
        if (subtotal - discount < 200m) goto Tax;
        shipping = 0m;
    Tax:
        tax = Math.Round((subtotal - discount + shipping) * taxRate, 2, MidpointRounding.AwayFromZero);
        total = Math.Round(subtotal - discount + shipping + tax, 2, MidpointRounding.AwayFromZero);
        return new PriceBreakdown(
            subtotal,
            [new("volume", volume), new("loyalty", loyalty), new("coupon", coupon)],
            discount, shipping, tax, total);
    Reject:
        throw new ArgumentException("The order or the tax rate is invalid.");
        #endregion
    }
}
