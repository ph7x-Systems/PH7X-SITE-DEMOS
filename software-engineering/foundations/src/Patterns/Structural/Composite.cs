namespace Patterns.Structural.Composite;

// The problem: a bundle is priced like a product and may contain bundles, and the code
// that asks for a price should not care which of the two it holds.

#region pattern-composite
public interface IOrderItem
{
    decimal Price { get; }
}

// The leaf.
public sealed record Product(string Sku, decimal Price) : IOrderItem;

// The composite: an item made of items, which may themselves be bundles.
public sealed class Bundle(decimal discountRate, params IOrderItem[] items) : IOrderItem
{
    public decimal Price => items.Sum(item => item.Price) * (1m - discountRate);
}
#endregion
