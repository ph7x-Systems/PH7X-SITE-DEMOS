using Pricing.Stage04Encapsulation;

namespace Pricing.Stage05Interfaces;

#region stage05-calculator
// The calculator knows that discounts exist, add up and are capped. It does not know
// which discounts there are: a new one is a new class, not a change to this one.
public sealed class PriceCalculator(IEnumerable<IDiscountPolicy> policies)
{
    private const decimal DiscountCapRate = 0.20m;
    private static readonly Money FreeShippingFrom = new(200m);
    private static readonly Money ShippingFee = new(7.50m);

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
        Money shipping = afterDiscount >= FreeShippingFrom ? Money.Zero : ShippingFee;
        Money tax = ((afterDiscount + shipping) * taxRate).Rounded();
        Money total = (afterDiscount + shipping + tax).Rounded();

        return new PriceBreakdown(
            subtotal.Amount, discounts, discount.Amount, shipping.Amount, tax.Amount, total.Amount);
    }
}
#endregion
