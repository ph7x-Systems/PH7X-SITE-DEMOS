using Pricing.Stage04Encapsulation;

namespace Pricing.Stage05Interfaces;

#region stage05-discount-policy
// The abstraction the calculator depends on. A policy answers one question: what is this
// order's discount under my rule?
public interface IDiscountPolicy
{
    string Name { get; }
    Money DiscountFor(Order order);
}
#endregion

#region stage05-policies
public sealed class VolumeDiscount : IDiscountPolicy
{
    private static readonly Money SmallFrom = new(1000m);
    private static readonly Money LargeFrom = new(5000m);

    public string Name => "volume";

    public Money DiscountFor(Order order) =>
        order.Subtotal >= LargeFrom ? (order.Subtotal * 0.10m).Rounded()
        : order.Subtotal >= SmallFrom ? (order.Subtotal * 0.05m).Rounded()
        : Money.Zero;
}

public sealed class LoyaltyDiscount : IDiscountPolicy
{
    public string Name => "loyalty";

    public Money DiscountFor(Order order) => order.Tier switch
    {
        CustomerTier.Silver => (order.Subtotal * 0.03m).Rounded(),
        CustomerTier.Gold => (order.Subtotal * 0.07m).Rounded(),
        _ => Money.Zero,
    };
}

public sealed class CouponDiscount : IDiscountPolicy
{
    public string Name => "coupon";

    public Money DiscountFor(Order order) =>
        order.CouponCode == Order.WelcomeCoupon && order.IsFirstOrder
            ? (order.Subtotal * 0.10m).Rounded()
            : Money.Zero;
}
#endregion
