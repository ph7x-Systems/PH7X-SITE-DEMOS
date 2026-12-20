using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Pricing.Stage07DependencyInjection;
using Pricing.Stage10Boundaries.Application;
using Pricing.Stage10Boundaries.Domain;

namespace Pricing.Host;

// Everything the host prints, as lines. Program writes them to the console; a test
// compares them with expected-output.txt.
public static class Report
{
    #region host-report
    public static IReadOnlyList<string> Lines()
    {
        List<string> lines = [];

        foreach (Stage stage in StageCatalogue.All)
        {
            foreach (SampleOrder sample in SampleOrders.All)
            {
                lines.Add(Line(stage.Name, sample.Name, stage.Price(sample.Order, SampleOrders.TaxRate)));
            }
        }

        lines.AddRange(ContainerLines());
        return lines;
    }
    #endregion

    #region host-container-use
    private static List<string> ContainerLines()
    {
        List<string> lines = [];
        using ServiceProvider provider = ContainerRoot.Build();

        IOrderRepository orders = provider.GetRequiredService<IOrderRepository>();
        foreach (SampleOrder sample in SampleOrders.All)
        {
            orders.Save(new OrderId(sample.Name), StageCatalogue.ToDomain(sample.Order));
        }

        foreach (SampleOrder sample in SampleOrders.All)
        {
            PricingService service = provider.GetRequiredService<PricingService>();
            lines.Add(Line("Stage 07 through the container", sample.Name,
                service.Price(StageCatalogue.ToEncapsulated(sample.Order), SampleOrders.TaxRate)));
        }

        foreach (SampleOrder sample in SampleOrders.All)
        {
            // One scope for one unit of work, disposed when the work is done.
            using IServiceScope scope = provider.CreateScope();
            PriceOrder useCase = scope.ServiceProvider.GetRequiredService<PriceOrder>();
            lines.Add(Line("Stage 10 through the container", sample.Name,
                StageCatalogue.FromQuote(useCase.Execute(new OrderId(sample.Name)))));
        }

        lines.AddRange(LifetimeLines(provider));
        return lines;
    }
    #endregion

    #region host-lifetimes
    private static List<string> LifetimeLines(ServiceProvider provider)
    {
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();
        IServiceProvider a = first.ServiceProvider, b = second.ServiceProvider;

        bool singletonShared = ReferenceEquals(
            a.GetRequiredService<IOrderRepository>(), b.GetRequiredService<IOrderRepository>());
        bool scopedSharedInScope = ReferenceEquals(
            a.GetRequiredService<IQuoteJournal>(), a.GetRequiredService<IQuoteJournal>());
        bool scopedSharedAcrossScopes = ReferenceEquals(
            a.GetRequiredService<IQuoteJournal>(), b.GetRequiredService<IQuoteJournal>());
        bool transientShared = ReferenceEquals(
            a.GetRequiredService<PriceOrder>(), a.GetRequiredService<PriceOrder>());

        return
        [
            $"Lifetime singleton | one instance across two scopes: {singletonShared}",
            $"Lifetime scoped    | one instance within a scope: {scopedSharedInScope}; across two scopes: {scopedSharedAcrossScopes}",
            $"Lifetime transient | one instance for two requests: {transientShared}",
        ];
    }
    #endregion

    #region host-line-format
    private static string Line(string stage, string order, PriceBreakdown price) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{stage,-30} | {order,-6} | subtotal {price.Subtotal,8:0.00} | discount {price.TotalDiscount,8:0.00} | shipping {price.Shipping,4:0.00} | tax {price.Tax,8:0.00} | total {price.Total,8:0.00}");
    #endregion
}
