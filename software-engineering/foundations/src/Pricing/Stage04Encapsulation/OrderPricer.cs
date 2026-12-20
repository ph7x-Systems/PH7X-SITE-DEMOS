namespace Pricing.Stage04Encapsulation;

#region stage04-price
// The pricer no longer validates the order: an Order cannot be built invalid. What is
// left here is the pricing itself, still written as fixed branches.
public static class OrderPricer
{
    private static readonly Money SmallVolumeFrom = new(1000m);
    private static readonly Money LargeVolumeFrom = new(5000m);
    private static readonly Money FreeShippingFrom = new(200m);
    private static readonly Money ShippingFee = new(7.50m);

    public static PriceBreakdown Price(Order order, decimal taxRate = 0.23m)
    {
        if (taxRate is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "The tax rate lies between 0 and 1.");
        }

        Money subtotal = order.Subtotal;

        Money volume = subtotal >= LargeVolumeFrom ? (subtotal * 0.10m).Rounded()
            : subtotal >= SmallVolumeFrom ? (subtotal * 0.05m).Rounded()
            : Money.Zero;
        Money loyalty = order.Tier switch
        {
            CustomerTier.Silver => (subtotal * 0.03m).Rounded(),
            CustomerTier.Gold => (subtotal * 0.07m).Rounded(),
            _ => Money.Zero,
        };
        Money coupon = order.CouponCode == Order.WelcomeCoupon && order.IsFirstOrder
            ? (subtotal * 0.10m).Rounded()
            : Money.Zero;

        Money discount = Money.Min(volume + loyalty + coupon, (subtotal * 0.20m).Rounded());
        Money afterDiscount = subtotal - discount;
        Money shipping = afterDiscount >= FreeShippingFrom ? Money.Zero : ShippingFee;
        Money tax = ((afterDiscount + shipping) * taxRate).Rounded();
        Money total = (afterDiscount + shipping + tax).Rounded();

        return new PriceBreakdown(
            subtotal.Amount,
            [new("volume", volume.Amount), new("loyalty", loyalty.Amount), new("coupon", coupon.Amount)],
            discount.Amount, shipping.Amount, tax.Amount, total.Amount);
    }
}
#endregion
