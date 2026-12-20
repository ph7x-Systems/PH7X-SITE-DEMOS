using Pricing.Stage04Encapsulation;
using Pricing.Stage05Interfaces;

namespace Pricing.Stage06Strategy;

// Strategy: the set of discount rules is chosen and combined while the program runs.
// The same idea is shown twice, with the Stage 05 interface and with plain delegates.

#region stage06-strategy-selection
// Policies picked by name at run time, for example from configuration.
public static class PolicySelection
{
    private static readonly Dictionary<string, Func<IDiscountPolicy>> Known = new()
    {
        ["volume"] = () => new VolumeDiscount(),
        ["loyalty"] = () => new LoyaltyDiscount(),
        ["coupon"] = () => new CouponDiscount(),
    };

    public static IReadOnlyList<IDiscountPolicy> Select(params string[] names) =>
        [.. names.Select(name => Known.TryGetValue(name, out Func<IDiscountPolicy>? create)
            ? create()
            : throw new ArgumentException($"Unknown discount policy '{name}'.", nameof(names)))];
}
#endregion

#region stage06-strategy-delegates
// The same three rules as functions. A policy with one method and no state is a
// function, and C# already has a type for that. Small rules compose into larger ones.
public static class DelegateRules
{
    public static Func<Order, Money> PercentOfSubtotal(decimal rate) =>
        order => (order.Subtotal * rate).Rounded();

    public static Func<Order, Money> OnlyWhen(Func<Order, bool> condition, Func<Order, Money> rule) =>
        order => condition(order) ? rule(order) : Money.Zero;

    public static readonly Func<Order, Money> Volume = order =>
        order.Subtotal >= new Money(5000m) ? PercentOfSubtotal(0.10m)(order)
        : order.Subtotal >= new Money(1000m) ? PercentOfSubtotal(0.05m)(order)
        : Money.Zero;

    public static readonly Func<Order, Money> Loyalty = order => order.Tier switch
    {
        CustomerTier.Silver => PercentOfSubtotal(0.03m)(order),
        CustomerTier.Gold => PercentOfSubtotal(0.07m)(order),
        _ => Money.Zero,
    };

    public static readonly Func<Order, Money> Coupon = OnlyWhen(
        order => order.CouponCode == Order.WelcomeCoupon && order.IsFirstOrder,
        PercentOfSubtotal(0.10m));

    public static IReadOnlyList<NamedRule> All =>
        [new("volume", Volume), new("loyalty", Loyalty), new("coupon", Coupon)];
}
#endregion

#region stage06-strategy-pricer
public sealed record NamedRule(string Name, Func<Order, Money> Rule);

// One pricer serves both forms. An interface with a single method converts to a delegate
// by naming the method, which is the whole of FromPolicies. Keep the interface when a
// policy has several operations, carries its own identity or is found by a container;
// use the delegate when the rule is one expression.
public sealed class StrategyPricer(IEnumerable<NamedRule> rules)
{
    private readonly IReadOnlyList<NamedRule> _rules = [.. rules];

    public static StrategyPricer FromPolicies(IEnumerable<IDiscountPolicy> policies) =>
        new(policies.Select(policy => new NamedRule(policy.Name, policy.DiscountFor)));

    public PriceBreakdown Price(Order order, decimal taxRate = 0.23m)
    {
        if (taxRate is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "The tax rate lies between 0 and 1.");
        }

        Money subtotal = order.Subtotal;
        List<DiscountLine> discounts =
            [.. _rules.Select(rule => new DiscountLine(rule.Name, rule.Rule(order).Amount))];

        Money requested = new(discounts.Sum(discount => discount.Amount));
        Money discount = Money.Min(requested, (subtotal * 0.20m).Rounded());
        Money afterDiscount = subtotal - discount;
        Money shipping = afterDiscount >= new Money(200m) ? Money.Zero : new Money(7.50m);
        Money tax = ((afterDiscount + shipping) * taxRate).Rounded();
        Money total = (afterDiscount + shipping + tax).Rounded();

        return new PriceBreakdown(
            subtotal.Amount, discounts, discount.Amount, shipping.Amount, tax.Amount, total.Amount);
    }
}
#endregion
