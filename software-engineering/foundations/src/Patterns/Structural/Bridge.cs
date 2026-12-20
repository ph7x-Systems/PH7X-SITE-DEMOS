using System.Globalization;

namespace Patterns.Structural.Bridge;

// The problem: what a document is and how it is written out are two separate choices,
// and inheritance alone would multiply them. Two kinds of document and two output
// formats give four combinations from four classes, not from four subclasses of each
// other.

#region pattern-bridge
public interface IRenderer
{
    string Render(string title, IEnumerable<(string Label, decimal Amount)> rows);
}

public sealed class TextRenderer : IRenderer
{
    public string Render(string title, IEnumerable<(string Label, decimal Amount)> rows) =>
        title + ": " + string.Join(", ", rows.Select(row => $"{row.Label} {Format(row.Amount)}"));

    private static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}

public sealed class CsvRenderer : IRenderer
{
    public string Render(string title, IEnumerable<(string Label, decimal Amount)> rows) =>
        string.Join("\n", rows.Select(row =>
            string.Create(CultureInfo.InvariantCulture, $"{title},{row.Label},{row.Amount:0.00}")));
}

public abstract class PriceDocument(IRenderer renderer)
{
    public string Print(decimal net, decimal tax) => renderer.Render(Title, Rows(net, tax));

    protected abstract string Title { get; }
    protected abstract IEnumerable<(string Label, decimal Amount)> Rows(decimal net, decimal tax);
}

public sealed class Quote(IRenderer renderer) : PriceDocument(renderer)
{
    protected override string Title => "Quote";
    protected override IEnumerable<(string, decimal)> Rows(decimal net, decimal tax) => [("net", net)];
}

public sealed class Invoice(IRenderer renderer) : PriceDocument(renderer)
{
    protected override string Title => "Invoice";
    protected override IEnumerable<(string, decimal)> Rows(decimal net, decimal tax) =>
        [("net", net), ("tax", tax), ("total", net + tax)];
}
#endregion
