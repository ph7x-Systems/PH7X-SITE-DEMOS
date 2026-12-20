namespace Patterns.Structural.Adapter;

// The problem: a tax table bought from a supplier speaks in its own terms, and the
// pricing code should keep speaking in its own.

#region pattern-adapter
// What the pricing code wants.
public interface ITaxRates
{
    decimal RateFor(string countryCode);
}

// What already exists and cannot be changed: numeric region codes, rates in basis points.
public sealed class LegacyTaxTable
{
    public int BasisPoints(int region) => region switch
    {
        351 => 2300,
        44 => 2000,
        _ => 0,
    };
}

public sealed class LegacyTaxTableAdapter(LegacyTaxTable legacy) : ITaxRates
{
    public decimal RateFor(string countryCode) => legacy.BasisPoints(RegionOf(countryCode)) / 10_000m;

    private static int RegionOf(string countryCode) => countryCode switch
    {
        "PT" => 351,
        "GB" => 44,
        _ => 0,
    };
}
#endregion
