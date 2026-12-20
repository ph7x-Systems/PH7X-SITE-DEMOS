namespace Pricing.Stage08Refactoring;

// Deliberately awkward, and deliberately correct. This is the code a team inherits: one
// long method, the same loop and the same rounding call written out again and again,
// numbers with no names, names with no meaning, and a flag argument that makes one
// method do two jobs. It is kept so that the refactored class can be compared with it.
public class LegacyPricing
{
    #region stage08-legacy-discounts
    // t: true = with tax, false = without
    public PriceBreakdown Calc(OrderData o, decimal r, bool t)
    {
        if (o == null || o.Lines == null || o.Lines.Count == 0) throw new ArgumentException("bad order");
        if (r < 0 || r > 1) throw new ArgumentException("bad rate");
        for (int i = 0; i < o.Lines.Count; i++)
        {
            if (o.Lines[i].Quantity < 1) throw new ArgumentException("bad qty");
            if (o.Lines[i].UnitPrice < 0) throw new ArgumentException("bad price");
        }
        decimal s = 0;
        for (int i = 0; i < o.Lines.Count; i++)
        {
            s = s + o.Lines[i].UnitPrice * o.Lines[i].Quantity;
        }
        decimal d1 = 0;
        if (s >= 5000) d1 = Math.Round(s * 0.10m, 2, MidpointRounding.AwayFromZero);
        else if (s >= 1000) d1 = Math.Round(s * 0.05m, 2, MidpointRounding.AwayFromZero);
        decimal d2 = 0;
        if ((int)o.Tier == 1) d2 = Math.Round(s * 0.03m, 2, MidpointRounding.AwayFromZero);
        else if ((int)o.Tier == 2) d2 = Math.Round(s * 0.07m, 2, MidpointRounding.AwayFromZero);
        else if ((int)o.Tier != 0) throw new ArgumentException("bad tier");
        decimal d3 = 0;
        if (o.CouponCode != null && o.CouponCode != "")
        {
            if (o.CouponCode != "WELCOME10") throw new ArgumentException("bad coupon");
            if (o.IsFirstOrder) d3 = Math.Round(s * 0.10m, 2, MidpointRounding.AwayFromZero);
        }
        decimal d = d1 + d2 + d3;
        if (d > Math.Round(s * 0.20m, 2, MidpointRounding.AwayFromZero))
        {
            d = Math.Round(s * 0.20m, 2, MidpointRounding.AwayFromZero);
        }
        #endregion

        #region stage08-legacy-totals
        decimal sh;
        decimal tx;
        decimal tot;
        if (t)
        {
            if (s - d >= 200) sh = 0; else sh = 7.50m;
            tx = Math.Round((s - d + sh) * r, 2, MidpointRounding.AwayFromZero);
            tot = Math.Round(s - d + sh + tx, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            if (s - d >= 200) sh = 0; else sh = 7.50m;
            tx = 0;
            tot = Math.Round(s - d + sh, 2, MidpointRounding.AwayFromZero);
        }
        List<DiscountLine> l = new List<DiscountLine>();
        l.Add(new DiscountLine("volume", d1));
        l.Add(new DiscountLine("loyalty", d2));
        l.Add(new DiscountLine("coupon", d3));
        return new PriceBreakdown(s, l, d, sh, tx, tot);
    }
    #endregion
}
