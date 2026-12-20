namespace Pricing.Tests;

internal static class BreakdownAssert
{
    public static void Equal(PriceBreakdown expected, PriceBreakdown actual)
    {
        Assert.Equal(expected.Subtotal, actual.Subtotal);
        Assert.Equal(expected.Discounts, actual.Discounts);
        Assert.Equal(expected.TotalDiscount, actual.TotalDiscount);
        Assert.Equal(expected.Shipping, actual.Shipping);
        Assert.Equal(expected.Tax, actual.Tax);
        Assert.Equal(expected.Total, actual.Total);
    }
}

// The proof that each redesign preserved behaviour: every stage, every order in the
// table, the same expected result.
public class StageEquivalenceTests
{
    #region test-stage-equivalence
    public static TheoryData<string, string> EveryStageWithEveryCase()
    {
        TheoryData<string, string> data = [];
        foreach (Stage stage in StageCatalogue.All)
        {
            foreach (OrderCase orderCase in OrderCases.All)
            {
                data.Add(stage.Name, orderCase.Name);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryStageWithEveryCase))]
    public void Every_stage_prices_every_order_in_the_table_identically(string stageName, string caseName)
    {
        Stage stage = StageCatalogue.All.Single(candidate => candidate.Name == stageName);
        OrderCase orderCase = OrderCases.Named(caseName);

        PriceBreakdown actual = stage.Price(orderCase.Order, orderCase.TaxRate);

        BreakdownAssert.Equal(orderCase.Expected, actual);
    }
    #endregion

    [Fact]
    public void The_table_holds_at_least_fourteen_orders_with_distinct_names()
    {
        Assert.True(OrderCases.All.Count >= 14);
        Assert.Equal(OrderCases.All.Count, OrderCases.All.Select(orderCase => orderCase.Name).Distinct().Count());
    }

    [Fact]
    public void The_catalogue_covers_stages_00_to_10_and_both_classes_of_stage_08()
    {
        string[] names = [.. StageCatalogue.All.Select(stage => stage.Name)];

        for (int number = 0; number <= 10; number++)
        {
            Assert.Contains(names, name => name.StartsWith($"Stage {number:00} ", StringComparison.Ordinal));
        }
        Assert.Contains("Stage 08 Legacy", names);
        Assert.Contains("Stage 08 Refactored", names);
    }

    [Fact]
    public void Entry_points_with_an_optional_tax_rate_default_to_23_percent()
    {
        OrderData order = OrderCases.Named("no discount").Order;
        PriceBreakdown expected = OrderCases.Named("no discount").Expected;

        BreakdownAssert.Equal(expected, Stage00Unstructured.UnstructuredPricing.Price(order));
        BreakdownAssert.Equal(expected, Stage01Procedural.ProceduralPricing.Price(order));
        BreakdownAssert.Equal(expected, Stage02NamedFunctions.OrderPricing.Price(order));
        BreakdownAssert.Equal(expected, Stage03Modules.OrderPricing.Price(order));
        BreakdownAssert.Equal(expected, Stage04Encapsulation.OrderPricer.Price(StageCatalogue.ToEncapsulated(order)));
        BreakdownAssert.Equal(expected, Stage07DependencyInjection.CompositionRoot.CreatePricingService()
            .Price(StageCatalogue.ToEncapsulated(order)));
        BreakdownAssert.Equal(expected, new Stage08Refactoring.RefactoredPricing().Price(order));
    }
}
