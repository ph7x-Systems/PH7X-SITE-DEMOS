using Pricing.Stage10Boundaries.Adapters;
using Pricing.Stage10Boundaries.Application;
using Pricing.Stage10Boundaries.Domain;
using Domain = Pricing.Stage09Domain;
using Encapsulated = Pricing.Stage04Encapsulation;

namespace Pricing;

// Every stage behind one signature, so that the host can print them side by side and the
// tests can run one table of orders against all of them. This file is plumbing: it adds
// no rule and hides none.

#region catalogue-stages
public sealed record Stage(string Name, Func<OrderData, decimal, PriceBreakdown> Price, Type Rejection);

public static class StageCatalogue
{
    public static IReadOnlyList<Stage> All { get; } =
    [
        new("Stage 00 Unstructured", Stage00Unstructured.UnstructuredPricing.Price, typeof(ArgumentException)),
        new("Stage 01 Procedural", Stage01Procedural.ProceduralPricing.Price, typeof(ArgumentException)),
        new("Stage 02 Named functions", Stage02NamedFunctions.OrderPricing.Price, typeof(ArgumentException)),
        new("Stage 03 Modules", Stage03Modules.OrderPricing.Price, typeof(ArgumentException)),
        new("Stage 04 Encapsulation",
            (order, rate) => Encapsulated.OrderPricer.Price(ToEncapsulated(order), rate),
            typeof(ArgumentException)),
        new("Stage 05 Interfaces",
            (order, rate) => new Stage05Interfaces.PriceCalculator(
                [new Stage05Interfaces.VolumeDiscount(), new Stage05Interfaces.LoyaltyDiscount(),
                    new Stage05Interfaces.CouponDiscount()])
                .Price(ToEncapsulated(order), rate),
            typeof(ArgumentException)),
        new("Stage 06 Strategy (policies)",
            (order, rate) => Stage06Strategy.StrategyPricer.FromPolicies(
                Stage06Strategy.PolicySelection.Select("volume", "loyalty", "coupon"))
                .Price(ToEncapsulated(order), rate),
            typeof(ArgumentException)),
        new("Stage 06 Strategy (delegates)",
            (order, rate) => new Stage06Strategy.StrategyPricer(Stage06Strategy.DelegateRules.All)
                .Price(ToEncapsulated(order), rate),
            typeof(ArgumentException)),
        new("Stage 07 Dependency injection",
            (order, rate) => Stage07DependencyInjection.CompositionRoot.CreatePricingService()
                .Price(ToEncapsulated(order), rate),
            typeof(ArgumentException)),
        new("Stage 08 Legacy",
            (order, rate) => new Stage08Refactoring.LegacyPricing().Calc(order, rate, true),
            typeof(ArgumentException)),
        new("Stage 08 Refactored",
            (order, rate) => new Stage08Refactoring.RefactoredPricing().Price(order, rate),
            typeof(ArgumentException)),
        new("Stage 09 Domain",
            (order, rate) => FromQuote(ToDomain(order).Price(
                new Domain.DiscountPolicy(), Domain.Percentage.FromFraction(rate))),
            typeof(Domain.DomainException)),
        new("Stage 10 Boundaries", PriceThroughUseCase, typeof(Domain.DomainException)),
    ];
    #endregion

    #region catalogue-mappings
    public static Encapsulated.Order ToEncapsulated(OrderData order) =>
        new(order.Lines.Select(line =>
                new Encapsulated.OrderLine(line.Sku, new Encapsulated.Money(line.UnitPrice), line.Quantity)),
            order.Tier, order.IsFirstOrder, order.CouponCode);

    // Raw input crosses into the domain here and nowhere else. Each conversion can
    // refuse: a quantity, a coupon and a tier are checked by the types that own them.
    public static Domain.Order ToDomain(OrderData order) =>
        Domain.Order.Place(
            order.Lines.Select(line => new Domain.OrderLine(
                line.Sku, Domain.Money.Of(line.UnitPrice), Domain.Quantity.Of(line.Quantity))),
            (Domain.CustomerTier)(int)order.Tier,
            order.IsFirstOrder,
            Domain.Coupon.Parse(order.CouponCode));

    public static PriceBreakdown FromQuote(Domain.Quote quote) =>
        new(quote.Subtotal.Amount,
            [.. quote.Discounts.Select(discount => new DiscountLine(discount.Name, discount.Amount.Amount))],
            quote.TotalDiscount.Amount, quote.Shipping.Amount, quote.Tax.Amount, quote.Total.Amount);

    private static PriceBreakdown PriceThroughUseCase(OrderData order, decimal rate)
    {
        OrderId id = new("catalogue");
        InMemoryOrderRepository orders = new();
        orders.Save(id, ToDomain(order));

        PriceOrder useCase = new(
            orders, new FixedTaxRateProvider(rate), new InMemoryQuoteJournal(), new Domain.DiscountPolicy());
        return FromQuote(useCase.Execute(id));
    }
    #endregion
}
