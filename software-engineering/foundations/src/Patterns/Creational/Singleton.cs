namespace Patterns.Creational.Singleton;

// The problem: there is one price list, every part of the program must see the same one,
// and the class itself is made the place to find it.

#region pattern-singleton
public sealed class PriceList
{
    // Lazy<T> creates the instance on first use and is safe across threads.
    private static readonly Lazy<PriceList> Lazy = new(() => new PriceList());

    private readonly Dictionary<string, decimal> _prices = new()
    {
        ["NOTEBOOK"] = 25.00m,
        ["PEN-SET"] = 49.90m,
    };

    private PriceList() { }

    public static PriceList Instance => Lazy.Value;

    public decimal PriceOf(string sku) => _prices[sku];
}
#endregion

// The cost is the global access, not the single instance. Any code can reach
// PriceList.Instance, so no signature shows who depends on it, a test cannot replace it,
// and if it ever holds mutable state every caller shares that state. When one instance
// is what is wanted, register the class as a singleton in a container and inject it:
// the host project shows that form. The lifetime is the same; the dependency is visible.
