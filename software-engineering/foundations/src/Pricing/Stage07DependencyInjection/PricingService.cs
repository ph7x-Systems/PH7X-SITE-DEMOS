using Pricing.Stage04Encapsulation;
using Pricing.Stage05Interfaces;

namespace Pricing.Stage07DependencyInjection;

#region stage07-shipping-policy
public interface IShippingPolicy
{
    Money ShippingFor(Money subtotalAfterDiscount);
}

public sealed class FlatRateShipping(Money fee, Money freeFrom) : IShippingPolicy
{
    public Money ShippingFor(Money subtotalAfterDiscount) =>
        subtotalAfterDiscount >= freeFrom ? Money.Zero : fee;
}
#endregion

#region stage07-pricing-service
// Constructor injection: the class states what it needs and never builds it. Everything
// it collaborates with arrives from outside, so a test or a different deployment can
// hand it something else without touching this code.
public sealed class PricingService(IEnumerable<IDiscountPolicy> policies, IShippingPolicy shipping)
{
    private const decimal DiscountCapRate = 0.20m;

    private readonly IReadOnlyList<IDiscountPolicy> _policies = [.. policies];

    public PriceBreakdown Price(Order order, decimal taxRate = 0.23m)
    {
        if (taxRate is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "The tax rate lies between 0 and 1.");
        }

        Money subtotal = order.Subtotal;
        List<DiscountLine> discounts =
            [.. _policies.Select(policy => new DiscountLine(policy.Name, policy.DiscountFor(order).Amount))];

        Money requested = new(discounts.Sum(discount => discount.Amount));
        Money discount = Money.Min(requested, (subtotal * DiscountCapRate).Rounded());
        Money afterDiscount = subtotal - discount;
        Money shippingCost = shipping.ShippingFor(afterDiscount);
        Money tax = ((afterDiscount + shippingCost) * taxRate).Rounded();
        Money total = (afterDiscount + shippingCost + tax).Rounded();

        return new PriceBreakdown(
            subtotal.Amount, discounts, discount.Amount, shippingCost.Amount, tax.Amount, total.Amount);
    }
}
#endregion

#region stage07-composition-root
// The composition root: the one place that knows every concrete class and wires the
// object graph by hand. No container is needed to inject dependencies; a container only
// automates this function.
public static class CompositionRoot
{
    public static PricingService CreatePricingService() =>
        new(
            policies: [new VolumeDiscount(), new LoyaltyDiscount(), new CouponDiscount()],
            shipping: new FlatRateShipping(fee: new Money(7.50m), freeFrom: new Money(200m)));
}
#endregion
