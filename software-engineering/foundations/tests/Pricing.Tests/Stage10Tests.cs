using Pricing.Stage09Domain;
using Pricing.Stage10Boundaries.Adapters;
using Pricing.Stage10Boundaries.Application;
using Pricing.Stage10Boundaries.Domain;

namespace Pricing.Tests;

public class Stage10Tests
{
    private static readonly OrderId Id = new("order-42");

    private static InMemoryOrderRepository RepositoryWith(string caseName)
    {
        InMemoryOrderRepository orders = new();
        orders.Save(Id, StageCatalogue.ToDomain(OrderCases.Named(caseName).Order));
        return orders;
    }

    [Fact]
    public void The_use_case_prices_a_stored_order_and_records_the_quote()
    {
        InMemoryQuoteJournal journal = new();
        PriceOrder useCase = new(
            RepositoryWith("cap exceeded"), new FixedTaxRateProvider(0.23m), journal, new DiscountPolicy());

        Quote quote = useCase.Execute(Id);

        Assert.Equal(Money.Of(1200.00m), quote.TotalDiscount);
        Assert.Equal(Money.Of(5904.00m), quote.Total);
        Assert.Equal([(Id, quote)], journal.Entries);
    }

    [Fact]
    public void An_order_that_is_not_stored_is_reported_and_nothing_is_recorded()
    {
        InMemoryQuoteJournal journal = new();
        PriceOrder useCase = new(
            new InMemoryOrderRepository(), new FixedTaxRateProvider(0.23m), journal, new DiscountPolicy());

        Assert.Throws<OrderNotFoundException>(() => useCase.Execute(Id));
        Assert.Empty(journal.Entries);
    }

    #region test-tax-port-double
    // A test double for the tax-rate port. The use case cannot tell it from the real
    // adapter, which is what the boundary is for.
    private sealed class StubTaxRates(decimal rate) : ITaxRateProvider
    {
        public int Calls { get; private set; }

        public Percentage CurrentRate()
        {
            Calls++;
            return Percentage.FromFraction(rate);
        }
    }

    [Fact]
    public void The_tax_rate_comes_from_the_port_and_from_nowhere_else()
    {
        StubTaxRates taxRates = new(0.06m);
        PriceOrder useCase = new(
            RepositoryWith("gold loyalty alone"), taxRates, new InMemoryQuoteJournal(), new DiscountPolicy());

        Quote quote = useCase.Execute(Id);

        // S = 500.00, L = 35.00, A = 465.00. T = 465.00 x 0.06 = 27.90. Tot = 492.90.
        Assert.Equal(Money.Of(27.90m), quote.Tax);
        Assert.Equal(Money.Of(492.90m), quote.Total);
        Assert.Equal(1, taxRates.Calls);
    }
    #endregion

    [Fact]
    public void An_invalid_rate_from_an_adapter_is_rejected_by_the_domain()
    {
        PriceOrder useCase = new(
            RepositoryWith("no discount"), new FixedTaxRateProvider(1.5m), new InMemoryQuoteJournal(), new DiscountPolicy());

        Assert.Throws<DomainException>(() => useCase.Execute(Id));
    }
}

public class Stage09DomainTests
{
    [Fact]
    public void Value_objects_are_equal_by_value()
    {
        Assert.Equal(Money.Of(10.00m), Money.Of(10m));
        Assert.Equal(Percentage.Of(20), Percentage.FromFraction(0.20m));
        Assert.Equal(Quantity.Of(3), Quantity.Of(3));
        Assert.Same(Coupon.Welcome10, Coupon.Parse("WELCOME10"));
    }

    [Fact]
    public void Value_objects_cannot_hold_a_forbidden_value()
    {
        Assert.Throws<DomainException>(() => Quantity.Of(0));
        Assert.Throws<DomainException>(() => Percentage.Of(101));
        Assert.Throws<DomainException>(() => Percentage.FromFraction(-0.01m));
        Assert.Throws<DomainException>(() => Coupon.Parse("SUMMER5"));
        Assert.Throws<DomainException>(() => new OrderLine("SKU-1", Money.Of(-0.01m), Quantity.Of(1)));
        Assert.Null(Coupon.Parse(null));
        Assert.Null(Coupon.Parse(""));
    }

    [Fact]
    public void The_discount_cap_is_twenty_percent_of_the_subtotal()
    {
        Assert.Equal(Money.Of(200.00m), DiscountCap.Apply(Money.Of(1000.00m), Money.Of(270.00m)));
        Assert.Equal(Money.Of(200.00m), DiscountCap.Apply(Money.Of(1000.00m), Money.Of(200.00m)));
        Assert.Equal(Money.Of(199.99m), DiscountCap.Apply(Money.Of(1000.00m), Money.Of(199.99m)));
    }

    [Fact]
    public void The_lines_of_an_order_cannot_be_changed_from_outside()
    {
        Order order = StageCatalogue.ToDomain(OrderCases.Named("no discount").Order);

        Assert.False(order.Lines is List<OrderLine>);
        Assert.Throws<NotSupportedException>(() => ((IList<OrderLine>)order.Lines).Clear());
    }
}
