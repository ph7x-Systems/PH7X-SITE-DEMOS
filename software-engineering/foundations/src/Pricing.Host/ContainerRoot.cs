using Microsoft.Extensions.DependencyInjection;
using Pricing.Stage04Encapsulation;
using Pricing.Stage05Interfaces;
using Pricing.Stage07DependencyInjection;
using Pricing.Stage10Boundaries.Adapters;
using Pricing.Stage10Boundaries.Application;
using DiscountPolicy = Pricing.Stage09Domain.DiscountPolicy;

namespace Pricing.Host;

// The same composition as the hand-written root of Stage 07, expressed as registrations.
// The container adds one thing a hand-written root has to manage itself: lifetimes.
public static class ContainerRoot
{
    #region host-container-stage10
    public static ServiceProvider Build(decimal taxRate = SampleOrders.TaxRate)
    {
        ServiceCollection services = new();

        // Singleton: one instance for the life of the container. Right for the in-memory
        // repository, which IS the stored data, and for objects with no state at all.
        services.AddSingleton<IOrderRepository, InMemoryOrderRepository>();
        services.AddSingleton<ITaxRateProvider>(new FixedTaxRateProvider(taxRate));
        services.AddSingleton<DiscountPolicy>();

        // Scoped: one instance per scope, and a scope is one unit of work (one request).
        // The journal collects what that unit of work did and is discarded with it.
        services.AddScoped<IQuoteJournal, InMemoryQuoteJournal>();

        // Transient: a new instance every time one is asked for. Right for a use case,
        // which is cheap, holds no state and must not outlive the scoped journal it uses.
        services.AddTransient<PriceOrder>();

        AddStage07(services);

        // Both checks are off unless asked for. They turn a wrong lifetime (a singleton
        // that captures a scoped service) into a failure at start-up.
        return services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
    #endregion

    #region host-container-stage07
    // Stage 07's object graph, registration for registration. Registering three
    // implementations of one interface injects all three, in this order, wherever an
    // IEnumerable<IDiscountPolicy> is asked for.
    private static void AddStage07(ServiceCollection services)
    {
        services.AddSingleton<IDiscountPolicy, VolumeDiscount>();
        services.AddSingleton<IDiscountPolicy, LoyaltyDiscount>();
        services.AddSingleton<IDiscountPolicy, CouponDiscount>();
        services.AddSingleton<IShippingPolicy>(
            new FlatRateShipping(fee: new Money(7.50m), freeFrom: new Money(200m)));
        services.AddTransient<PricingService>();
    }
    #endregion
}
