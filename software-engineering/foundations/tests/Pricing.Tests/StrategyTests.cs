using Pricing.Stage04Encapsulation;
using Pricing.Stage05Interfaces;
using Pricing.Stage06Strategy;

namespace Pricing.Tests;

public class StrategyTests
{
    // Gold, first order, WELCOME10, S = 6,000.00: the "cap exceeded" order of the table.
    private static readonly Order Capped = StageCatalogue.ToEncapsulated(OrderCases.Named("cap exceeded").Order);

    private sealed class FlatDiscount(decimal amount) : IDiscountPolicy
    {
        public string Name => "flat";
        public Money DiscountFor(Order order) => new(amount);
    }

    #region test-strategy-substitution
    [Fact]
    public void An_order_priced_with_no_policies_has_no_discount()
    {
        PriceBreakdown price = new PriceCalculator([]).Price(Capped);

        // S = 6,000.00, D = 0. T = 6,000.00 x 0.23 = 1,380.00. Tot = 7,380.00.
        Assert.Empty(price.Discounts);
        Assert.Equal(0m, price.TotalDiscount);
        Assert.Equal(7380.00m, price.Total);
    }

    [Fact]
    public void Replacing_a_policy_changes_the_result_as_expected()
    {
        PriceCalculator standard = new([new VolumeDiscount(), new LoyaltyDiscount(), new CouponDiscount()]);
        PriceCalculator substituted = new([new VolumeDiscount(), new FlatDiscount(50.00m), new CouponDiscount()]);

        // Standard: V 600 + L 420 + C 600 = 1,620, capped at 1,200.
        // Substituted: V 600 + flat 50 + C 600 = 1,250, capped at 1,200: the total is the same.
        Assert.Equal(1200.00m, standard.Price(Capped).TotalDiscount);
        Assert.Equal(1200.00m, substituted.Price(Capped).TotalDiscount);
        Assert.Equal(
            [new("volume", 600.00m), new("flat", 50.00m), new("coupon", 600.00m)],
            substituted.Price(Capped).Discounts);

        // Without the coupon policy the cap no longer hides the difference:
        // V 600 + flat 50 = 650. A = 5,350. T = 1,230.50. Tot = 6,580.50.
        PriceBreakdown uncapped = new PriceCalculator([new VolumeDiscount(), new FlatDiscount(50.00m)]).Price(Capped);
        Assert.Equal(650.00m, uncapped.TotalDiscount);
        Assert.Equal(6580.50m, uncapped.Total);
    }
    #endregion

    [Fact]
    public void Policies_are_selected_by_name_at_run_time()
    {
        StrategyPricer loyaltyOnly = StrategyPricer.FromPolicies(PolicySelection.Select("loyalty"));

        // L = 7% of 6,000.00 = 420.00. A = 5,580.00. T = 1,283.40. Tot = 6,863.40.
        PriceBreakdown price = loyaltyOnly.Price(Capped);
        Assert.Equal([new DiscountLine("loyalty", 420.00m)], price.Discounts);
        Assert.Equal(6863.40m, price.Total);
    }

    [Fact]
    public void Selecting_an_unknown_policy_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => PolicySelection.Select("volume", "birthday"));
    }

    [Fact]
    public void A_delegate_is_a_strategy_without_an_interface()
    {
        StrategyPricer pricer = new([new NamedRule("flat", _ => new Money(50.00m))]);

        // D = 50.00. A = 5,950.00. T = 1,368.50. Tot = 7,318.50.
        PriceBreakdown price = pricer.Price(Capped);
        Assert.Equal(50.00m, price.TotalDiscount);
        Assert.Equal(7318.50m, price.Total);
    }

    [Fact]
    public void Delegates_compose_into_new_rules()
    {
        Func<Order, Money> goldOnlyTwoPercent = DelegateRules.OnlyWhen(
            order => order.Tier == CustomerTier.Gold, DelegateRules.PercentOfSubtotal(0.02m));
        Order silver = StageCatalogue.ToEncapsulated(OrderCases.Named("silver loyalty alone").Order);

        Assert.Equal(new Money(120.00m), goldOnlyTwoPercent(Capped));
        Assert.Equal(Money.Zero, goldOnlyTwoPercent(silver));
    }

    public static TheoryData<string> EveryCase() => [.. OrderCases.All.Select(orderCase => orderCase.Name)];

    [Theory]
    [MemberData(nameof(EveryCase))]
    public void The_interface_form_and_the_delegate_form_give_the_same_result(string caseName)
    {
        OrderCase orderCase = OrderCases.Named(caseName);
        Order order = StageCatalogue.ToEncapsulated(orderCase.Order);

        PriceBreakdown withPolicies = StrategyPricer
            .FromPolicies(PolicySelection.Select("volume", "loyalty", "coupon")).Price(order, orderCase.TaxRate);
        PriceBreakdown withDelegates = new StrategyPricer(DelegateRules.All).Price(order, orderCase.TaxRate);

        BreakdownAssert.Equal(withPolicies, withDelegates);
    }
}
