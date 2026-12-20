namespace Pricing.Stage09Domain;

#region stage09-discount-cap
// A business rule with a name and a home. "Discounts never exceed 20% of the subtotal"
// is something the business says aloud, so the model says it too.
public static class DiscountCap
{
    public static readonly Percentage Limit = Percentage.Of(20);

    public static Money Apply(Money subtotal, Money requested) =>
        Money.Min(requested, Limit.AppliedTo(subtotal));
}
#endregion

#region stage09-shipping-rule
public static class ShippingRule
{
    private static readonly Money Fee = Money.Of(7.50m);
    private static readonly Money FreeFrom = Money.Of(200m);

    public static Money For(Money subtotalAfterDiscount) =>
        subtotalAfterDiscount >= FreeFrom ? Money.Zero : Fee;
}
#endregion

#region stage09-discount-policy
// A domain service: behaviour that belongs to the domain but to no single entity or
// value object. It decides which discounts an order earns; it holds no state.
public sealed class DiscountPolicy
{
    private static readonly Money SmallVolumeFrom = Money.Of(1000m);
    private static readonly Money LargeVolumeFrom = Money.Of(5000m);

    public IReadOnlyList<Discount> DiscountsFor(Order order) =>
    [
        new("volume", VolumeRate(order).AppliedTo(order.Subtotal)),
        new("loyalty", LoyaltyRate(order).AppliedTo(order.Subtotal)),
        new("coupon", CouponRate(order).AppliedTo(order.Subtotal)),
    ];

    private static Percentage VolumeRate(Order order) =>
        order.Subtotal >= LargeVolumeFrom ? Percentage.Of(10)
        : order.Subtotal >= SmallVolumeFrom ? Percentage.Of(5)
        : Percentage.Zero;

    private static Percentage LoyaltyRate(Order order) => order.Tier switch
    {
        CustomerTier.Silver => Percentage.Of(3),
        CustomerTier.Gold => Percentage.Of(7),
        _ => Percentage.Zero,
    };

    private static Percentage CouponRate(Order order) =>
        order.Coupon == Coupon.Welcome10 && order.IsFirstOrder ? Percentage.Of(10) : Percentage.Zero;
}
#endregion
