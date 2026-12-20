using Pricing.Stage08Refactoring;

namespace Pricing.Tests;

// Characterisation tests record what the code does today, not what anyone thinks it
// should do. They pin LegacyPricing down first, flag argument included, so that it can
// be changed safely. The same tests then run, unchanged, against RefactoredPricing:
// the base class holds the tests and each derived class names the code under test.

#region test-stage08-characterisation
public abstract class Stage08Characterisation
{
    protected abstract PriceBreakdown WithTax(OrderData order, decimal taxRate);
    protected abstract PriceBreakdown WithoutTax(OrderData order);

    private static OrderData Order(decimal amount, CustomerTier tier, bool first = false, string? coupon = null) =>
        new([new("SKU-1", amount, 1)], tier, first, coupon);

    [Fact]
    public void Characterisation_a_small_standard_order_pays_shipping_and_tax()
    {
        PriceBreakdown price = WithTax(Order(99.90m, CustomerTier.Standard), 0.23m);

        Assert.Equal((0m, 7.50m, 24.70m, 132.10m), (price.TotalDiscount, price.Shipping, price.Tax, price.Total));
    }

    [Fact]
    public void Characterisation_discounts_are_reported_in_the_order_volume_loyalty_coupon()
    {
        PriceBreakdown price = WithTax(Order(2000.00m, CustomerTier.Silver, first: true, "WELCOME10"), 0.23m);

        Assert.Equal(
            [new("volume", 100.00m), new("loyalty", 60.00m), new("coupon", 200.00m)],
            price.Discounts);
        Assert.Equal(2017.20m, price.Total);
    }

    [Fact]
    public void Characterisation_the_discount_stops_at_a_fifth_of_the_subtotal()
    {
        PriceBreakdown price = WithTax(Order(6000.00m, CustomerTier.Gold, first: true, "WELCOME10"), 0.23m);

        Assert.Equal(1200.00m, price.TotalDiscount);
        Assert.Equal(5904.00m, price.Total);
    }

    [Fact]
    public void Characterisation_without_tax_the_total_is_the_discounted_subtotal_plus_shipping()
    {
        PriceBreakdown price = WithoutTax(Order(101.50m, CustomerTier.Silver));

        // L = 3.045 -> 3.05. A = 98.45. Sh = 7.50. No tax. Tot = 105.95.
        Assert.Equal((3.05m, 7.50m, 0m, 105.95m), (price.TotalDiscount, price.Shipping, price.Tax, price.Total));
    }
    #endregion

    [Fact]
    public void Characterisation_without_tax_equals_with_tax_at_a_rate_of_zero()
    {
        foreach (OrderCase orderCase in OrderCases.All)
        {
            BreakdownAssert.Equal(WithTax(orderCase.Order, 0m), WithoutTax(orderCase.Order));
        }
    }

    [Fact]
    public void Characterisation_a_coupon_on_a_later_order_is_accepted_and_gives_nothing()
    {
        PriceBreakdown price = WithTax(Order(500.00m, CustomerTier.Standard, first: false, "WELCOME10"), 0.23m);

        Assert.Equal(0m, price.TotalDiscount);
        Assert.Equal(615.00m, price.Total);
    }

    [Fact]
    public void Characterisation_invalid_input_is_rejected_with_an_argument_exception()
    {
        Assert.ThrowsAny<ArgumentException>(() => WithTax(new OrderData([], CustomerTier.Standard, false), 0.23m));
        Assert.ThrowsAny<ArgumentException>(() => WithTax(Order(10m, (CustomerTier)7), 0.23m));
        Assert.ThrowsAny<ArgumentException>(() => WithTax(Order(10m, CustomerTier.Standard, coupon: "NOPE"), 0.23m));
        Assert.ThrowsAny<ArgumentException>(() => WithTax(Order(-1m, CustomerTier.Standard), 0.23m));
        Assert.ThrowsAny<ArgumentException>(() => WithTax(Order(10m, CustomerTier.Standard), 1.5m));
        Assert.ThrowsAny<ArgumentException>(() => WithoutTax(new OrderData([], CustomerTier.Standard, false)));
    }
}

#region test-stage08-both-classes
public sealed class LegacyPricingCharacterisationTests : Stage08Characterisation
{
    private readonly LegacyPricing _legacy = new();

    protected override PriceBreakdown WithTax(OrderData order, decimal taxRate) => _legacy.Calc(order, taxRate, true);
    protected override PriceBreakdown WithoutTax(OrderData order) => _legacy.Calc(order, 0.23m, false);
}

public sealed class RefactoredPricingCharacterisationTests : Stage08Characterisation
{
    private readonly RefactoredPricing _refactored = new();

    protected override PriceBreakdown WithTax(OrderData order, decimal taxRate) => _refactored.Price(order, taxRate);
    protected override PriceBreakdown WithoutTax(OrderData order) => _refactored.PriceBeforeTax(order);
}
#endregion
