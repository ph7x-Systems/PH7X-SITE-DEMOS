using System.Globalization;

namespace Patterns.Behavioral.TemplateMethod;

// The problem: every price summary is produced by the same steps in the same order and
// only some steps differ, so the order of the steps is written once.

#region pattern-template-method
public abstract class PriceSummary
{
    // The template method: the steps and their order are fixed here.
    public string Render(decimal net)
    {
        decimal tax = Tax(net);
        return string.Create(CultureInfo.InvariantCulture,
            $"{Title}: net {net:0.00}, tax {tax:0.00}, total {net + tax:0.00}");
    }

    protected abstract string Title { get; }
    protected abstract decimal Tax(decimal net);
}

public sealed class DomesticSummary : PriceSummary
{
    protected override string Title => "Domestic";
    protected override decimal Tax(decimal net) => Math.Round(net * 0.23m, 2, MidpointRounding.AwayFromZero);
}

public sealed class ExportSummary : PriceSummary
{
    protected override string Title => "Export";
    protected override decimal Tax(decimal net) => 0m;
}
#endregion

#region pattern-template-method-modern
// Composition in place of inheritance: the varying step is handed in as a delegate.
// One sealed class, no hierarchy, and the step can be chosen while the program runs.
public sealed class ComposedSummary(string title, Func<decimal, decimal> tax)
{
    public string Render(decimal net)
    {
        decimal taxAmount = tax(net);
        return string.Create(CultureInfo.InvariantCulture,
            $"{title}: net {net:0.00}, tax {taxAmount:0.00}, total {net + taxAmount:0.00}");
    }
}
#endregion
