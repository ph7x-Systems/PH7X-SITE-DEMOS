using System.Collections.Immutable;
using Patterns.Creational.AbstractFactory;
using Patterns.Creational.Builder;
using Patterns.Creational.Prototype;
using Patterns.Creational.Singleton;
using FactoryMethod = Patterns.Creational.FactoryMethod;

namespace Pricing.Tests;

public class CreationalPatternTests
{
    [Fact]
    public void AbstractFactory_each_market_supplies_a_matching_family_of_rules()
    {
        // Domestic: (100.00 + 7.50) x 1.23 = 132.225. Export: (100.00 + 25.00) x 1.00 = 125.00.
        Assert.Equal(132.225m, new Checkout(new DomesticMarket()).Total(100.00m));
        Assert.Equal(125.00m, new Checkout(new ExportMarket()).Total(100.00m));
    }

    [Fact]
    public void Builder_assembles_an_order_step_by_step_and_refuses_an_empty_one()
    {
        Order order = new OrderBuilder()
            .AddLine("NOTEBOOK", 25.00m, 2).AddLine("PEN-SET", 49.90m)
            .ForTier("Gold").WithCoupon("WELCOME10").Build();

        Assert.Equal([new Line("NOTEBOOK", 25.00m, 2), new Line("PEN-SET", 49.90m, 1)], order.Lines);
        Assert.Equal(("Gold", "WELCOME10"), (order.Tier, order.Coupon));
        Assert.Throws<InvalidOperationException>(() => new OrderBuilder().ForTier("Gold").Build());
    }

    [Fact]
    public void Builder_and_required_members_describe_the_same_order()
    {
        Order built = new OrderBuilder().AddLine("NOTEBOOK", 25.00m, 2).ForTier("Silver").Build();
        OrderDraft initialised = new() { Lines = [new Line("NOTEBOOK", 25.00m, 2)], Tier = "Silver" };

        Assert.Equal(built.Lines, initialised.Lines);
        Assert.Equal((built.Tier, built.Coupon), (initialised.Tier, initialised.Coupon));
        Assert.Equal("Standard", new OrderDraft { Lines = [] }.Tier);
    }

    [Fact]
    public void FactoryMethod_the_subclass_decides_which_discount_is_created()
    {
        Assert.Equal(1000.00m, new FactoryMethod.StandardCheckout().Total(1000.00m));
        Assert.Equal(930.00m, new FactoryMethod.GoldCheckout().Total(1000.00m));
    }

    [Fact]
    public void FactoryMethod_and_a_func_factory_give_the_same_totals()
    {
        FactoryMethod.FuncCheckout standard = new(() => new FactoryMethod.NoDiscount());
        FactoryMethod.FuncCheckout gold = new(() => new FactoryMethod.PercentageDiscount(0.07m));

        Assert.Equal(new FactoryMethod.StandardCheckout().Total(1000.00m), standard.Total(1000.00m));
        Assert.Equal(new FactoryMethod.GoldCheckout().Total(1000.00m), gold.Total(1000.00m));
    }

    [Fact]
    public void Prototype_a_clone_can_change_without_changing_the_original()
    {
        OrderTemplate original = new("Standard", ["NOTEBOOK"]);

        OrderTemplate copy = original.Clone();
        copy.Tier = "Gold";
        copy.Skus.Add("PEN-SET");

        Assert.Equal("Standard", original.Tier);
        Assert.Equal(["NOTEBOOK"], original.Skus);
        Assert.Equal(["NOTEBOOK", "PEN-SET"], copy.Skus);
    }

    [Fact]
    public void Prototype_and_a_record_copied_with_with_give_the_same_copy()
    {
        OrderTemplate classic = new("Standard", ["NOTEBOOK"]);
        OrderTemplate classicCopy = classic.Clone();
        classicCopy.Tier = "Gold";
        classicCopy.Skus.Add("PEN-SET");

        OrderSnapshot modern = new("Standard", ["NOTEBOOK"]);
        OrderSnapshot modernCopy = modern.ForTier("Gold").Adding("PEN-SET");

        Assert.Equal(classicCopy.Tier, modernCopy.Tier);
        Assert.Equal(classicCopy.Skus, modernCopy.Skus);
        Assert.Equal(("Standard", 1), (modern.Tier, modern.Skus.Length));
    }

    [Fact]
    public void Singleton_every_caller_reaches_the_same_instance()
    {
        Assert.Same(PriceList.Instance, PriceList.Instance);
        Assert.Equal(49.90m, PriceList.Instance.PriceOf("PEN-SET"));
        Assert.Empty(typeof(PriceList).GetConstructors());
    }
}
