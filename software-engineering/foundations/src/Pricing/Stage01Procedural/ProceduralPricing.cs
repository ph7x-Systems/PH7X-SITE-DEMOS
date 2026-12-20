namespace Pricing.Stage01Procedural;

// Structured programming: sequence, selection and iteration only, so the routine can be
// read from top to bottom and no block is entered halfway. Invalid input leaves by an
// exception, so the exit is not strictly single. It is still one long routine, and every
// rule is still a literal in the middle of it.
public static class ProceduralPricing
{
    public static PriceBreakdown Price(OrderData order, decimal taxRate = 0.23m)
    {
        #region stage01-input
        ArgumentNullException.ThrowIfNull(order);
        if (order.Lines.Count == 0)
        {
            throw new ArgumentException("An order needs at least one line.", nameof(order));
        }
        if (taxRate < 0m || taxRate > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "The tax rate lies between 0 and 1.");
        }

        decimal subtotal = 0m;
        foreach (OrderLineData line in order.Lines)
        {
            if (line.Quantity < 1)
            {
                throw new ArgumentException("A quantity is at least 1.", nameof(order));
            }
            if (line.UnitPrice < 0m)
            {
                throw new ArgumentException("A unit price cannot be negative.", nameof(order));
            }
            subtotal += line.UnitPrice * line.Quantity;
        }
        #endregion

        #region stage01-discounts
        decimal volume = 0m;
        if (subtotal >= 1000m)
        {
            if (subtotal >= 5000m)
            {
                volume = Math.Round(subtotal * 0.10m, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                volume = Math.Round(subtotal * 0.05m, 2, MidpointRounding.AwayFromZero);
            }
        }

        decimal loyalty = 0m;
        if (order.Tier == CustomerTier.Silver)
        {
            loyalty = Math.Round(subtotal * 0.03m, 2, MidpointRounding.AwayFromZero);
        }
        else if (order.Tier == CustomerTier.Gold)
        {
            loyalty = Math.Round(subtotal * 0.07m, 2, MidpointRounding.AwayFromZero);
        }
        else if (order.Tier != CustomerTier.Standard)
        {
            throw new ArgumentException("Unknown customer tier.", nameof(order));
        }

        decimal coupon = 0m;
        if (!string.IsNullOrEmpty(order.CouponCode))
        {
            if (order.CouponCode == "WELCOME10")
            {
                if (order.IsFirstOrder)
                {
                    coupon = Math.Round(subtotal * 0.10m, 2, MidpointRounding.AwayFromZero);
                }
            }
            else
            {
                throw new ArgumentException("Unknown coupon.", nameof(order));
            }
        }
        #endregion

        #region stage01-totals
        decimal discount = volume + loyalty + coupon;
        decimal cap = Math.Round(subtotal * 0.20m, 2, MidpointRounding.AwayFromZero);
        if (discount > cap)
        {
            discount = cap;
        }

        decimal shipping = 7.50m;
        if (subtotal - discount >= 200m)
        {
            shipping = 0m;
        }

        decimal tax = Math.Round((subtotal - discount + shipping) * taxRate, 2, MidpointRounding.AwayFromZero);
        decimal total = Math.Round(subtotal - discount + shipping + tax, 2, MidpointRounding.AwayFromZero);

        return new PriceBreakdown(
            subtotal,
            [new("volume", volume), new("loyalty", loyalty), new("coupon", coupon)],
            discount, shipping, tax, total);
        #endregion
    }
}
