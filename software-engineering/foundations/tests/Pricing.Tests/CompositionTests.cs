using Microsoft.Extensions.DependencyInjection;
using Pricing.Host;
using Pricing.Stage05Interfaces;
using Pricing.Stage07DependencyInjection;
using Pricing.Stage10Boundaries.Application;
using Pricing.Stage10Boundaries.Domain;

namespace Pricing.Tests;

public class CompositionTests
{
    public static TheoryData<string> EveryCase() => [.. OrderCases.All.Select(orderCase => orderCase.Name)];

    #region test-composition-roots-agree
    [Theory]
    [MemberData(nameof(EveryCase))]
    public void The_hand_written_root_and_the_container_root_give_the_same_result(string caseName)
    {
        OrderCase orderCase = OrderCases.Named(caseName);
        using ServiceProvider provider = ContainerRoot.Build();

        PricingService byHand = CompositionRoot.CreatePricingService();
        PricingService byContainer = provider.GetRequiredService<PricingService>();

        PriceBreakdown fromHand = byHand.Price(StageCatalogue.ToEncapsulated(orderCase.Order), orderCase.TaxRate);
        PriceBreakdown fromContainer = byContainer.Price(StageCatalogue.ToEncapsulated(orderCase.Order), orderCase.TaxRate);

        BreakdownAssert.Equal(orderCase.Expected, fromHand);
        BreakdownAssert.Equal(fromHand, fromContainer);
    }
    #endregion

    [Fact]
    public void The_container_injects_the_three_policies_in_registration_order()
    {
        using ServiceProvider provider = ContainerRoot.Build();

        string[] names = [.. provider.GetServices<IDiscountPolicy>().Select(policy => policy.Name)];

        Assert.Equal(["volume", "loyalty", "coupon"], names);
    }

    #region test-lifetimes
    [Fact]
    public void A_singleton_is_one_instance_for_the_whole_container()
    {
        using ServiceProvider provider = ContainerRoot.Build();
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();

        Assert.Same(
            first.ServiceProvider.GetRequiredService<IOrderRepository>(),
            second.ServiceProvider.GetRequiredService<IOrderRepository>());
        Assert.Same(
            provider.GetRequiredService<IOrderRepository>(),
            first.ServiceProvider.GetRequiredService<IOrderRepository>());
    }

    [Fact]
    public void A_scoped_service_is_one_instance_per_scope()
    {
        using ServiceProvider provider = ContainerRoot.Build();
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();

        Assert.Same(
            first.ServiceProvider.GetRequiredService<IQuoteJournal>(),
            first.ServiceProvider.GetRequiredService<IQuoteJournal>());
        Assert.NotSame(
            first.ServiceProvider.GetRequiredService<IQuoteJournal>(),
            second.ServiceProvider.GetRequiredService<IQuoteJournal>());
    }

    [Fact]
    public void A_transient_service_is_a_new_instance_every_time()
    {
        using ServiceProvider provider = ContainerRoot.Build();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotSame(
            scope.ServiceProvider.GetRequiredService<PriceOrder>(),
            scope.ServiceProvider.GetRequiredService<PriceOrder>());
    }

    #endregion

    #region test-scope-validation
    [Fact]
    public void A_scoped_service_cannot_be_resolved_outside_a_scope()
    {
        using ServiceProvider provider = ContainerRoot.Build();

        // Scope validation is switched on in the container root. The use case is
        // transient but needs the scoped journal, so the root provider refuses both.
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IQuoteJournal>());
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<PriceOrder>());
    }
    #endregion

    [Theory]
    [MemberData(nameof(EveryCase))]
    public void The_use_case_composed_by_the_container_prices_the_table(string caseName)
    {
        OrderCase orderCase = OrderCases.Named(caseName);
        using ServiceProvider provider = ContainerRoot.Build(orderCase.TaxRate);
        OrderId id = new("order-1");
        provider.GetRequiredService<IOrderRepository>().Save(id, StageCatalogue.ToDomain(orderCase.Order));

        using IServiceScope scope = provider.CreateScope();
        PriceBreakdown actual = StageCatalogue.FromQuote(
            scope.ServiceProvider.GetRequiredService<PriceOrder>().Execute(id));

        BreakdownAssert.Equal(orderCase.Expected, actual);
    }
}
