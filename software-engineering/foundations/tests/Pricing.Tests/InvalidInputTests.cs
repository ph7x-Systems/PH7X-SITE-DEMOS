namespace Pricing.Tests;

// Rule 10. Every stage validates, so every stage is asked to reject every invalid input.
// Stages 00 to 08 reject with ArgumentException (or a class derived from it); stages 09
// and 10 reject with the domain's own DomainException.
public class InvalidInputTests
{
    private static readonly OrderLineData ValidLine = new("SKU-1", 10.00m, 1);

    public static IReadOnlyDictionary<string, (OrderData Order, decimal TaxRate)> InvalidInputs { get; } =
        new Dictionary<string, (OrderData, decimal)>
        {
            ["no lines"] = (new OrderData([], CustomerTier.Standard, false), 0.23m),
            ["quantity zero"] = (new OrderData([new("SKU-1", 10.00m, 0)], CustomerTier.Standard, false), 0.23m),
            ["quantity negative"] = (new OrderData([ValidLine, new("SKU-2", 10.00m, -1)], CustomerTier.Standard, false), 0.23m),
            ["negative unit price"] = (new OrderData([new("SKU-1", -0.01m, 1)], CustomerTier.Standard, false), 0.23m),
            ["unknown tier"] = (new OrderData([ValidLine], (CustomerTier)99, false), 0.23m),
            ["unknown coupon"] = (new OrderData([ValidLine], CustomerTier.Standard, true, "SUMMER5"), 0.23m),
            ["coupon in the wrong case"] = (new OrderData([ValidLine], CustomerTier.Standard, true, "welcome10"), 0.23m),
            ["tax rate below zero"] = (new OrderData([ValidLine], CustomerTier.Standard, false), -0.01m),
            ["tax rate above one"] = (new OrderData([ValidLine], CustomerTier.Standard, false), 1.01m),
        };

    public static TheoryData<string, string> EveryStageWithEveryInvalidInput()
    {
        TheoryData<string, string> data = [];
        foreach (Stage stage in StageCatalogue.All)
        {
            foreach (string input in InvalidInputs.Keys)
            {
                data.Add(stage.Name, input);
            }
        }
        return data;
    }

    #region test-invalid-input
    [Theory]
    [MemberData(nameof(EveryStageWithEveryInvalidInput))]
    public void Every_stage_rejects_invalid_input(string stageName, string inputName)
    {
        Stage stage = StageCatalogue.All.Single(candidate => candidate.Name == stageName);
        (OrderData order, decimal taxRate) = InvalidInputs[inputName];

        Exception? rejection = Record.Exception(() => stage.Price(order, taxRate));

        Assert.NotNull(rejection);
        Assert.IsAssignableFrom(stage.Rejection, rejection);
    }
    #endregion

    public static TheoryData<string> EveryStage() => [.. StageCatalogue.All.Select(stage => stage.Name)];

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void Every_stage_accepts_the_boundary_values_that_are_valid(string stageName)
    {
        Stage stage = StageCatalogue.All.Single(candidate => candidate.Name == stageName);
        OrderData free = new([new("SKU-1", 0m, 1)], CustomerTier.Standard, false);

        // A unit price of zero and tax rates of exactly 0 and exactly 1 are all valid.
        // S = 0, Sh = 7.50; at rate 1 the tax equals the taxable amount: Tot = 15.00.
        Assert.Equal(7.50m, stage.Price(free, 0m).Total);
        Assert.Equal(15.00m, stage.Price(free, 1m).Total);
    }
}
