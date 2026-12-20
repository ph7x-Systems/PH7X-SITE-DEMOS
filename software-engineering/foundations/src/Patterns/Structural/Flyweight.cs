namespace Patterns.Structural.Flyweight;

// The problem: very many order lines repeat the same product data, and memory is spent
// on the repetition.
// Ten thousand order lines for the same product need one description of that product.

#region pattern-flyweight
// Intrinsic state: the same for every line of this product, so it is shared.
public sealed record ProductInfo(string Sku, string Description, decimal UnitPrice);

// Extrinsic state: differs line by line, so it stays with the line.
public sealed record OrderLine(ProductInfo Product, int Quantity);

public sealed class ProductCatalogue
{
    private readonly Dictionary<string, ProductInfo> _shared = [];

    public int Created => _shared.Count;

    public ProductInfo Get(string sku)
    {
        if (!_shared.TryGetValue(sku, out ProductInfo? info))
        {
            info = new ProductInfo(sku, $"Product {sku}", 25.00m);
            _shared[sku] = info;
        }
        return info;
    }
}
#endregion

#region pattern-flyweight-modern
// The runtime already keeps a flyweight pool for strings. Interning returns the one
// shared instance for a given text, so equal SKUs read from ten thousand rows cost one
// string. A cached immutable value object, as above, is the same idea for other types.
public static class Skus
{
    public static string Shared(string sku) => string.Intern(sku);
}
#endregion
