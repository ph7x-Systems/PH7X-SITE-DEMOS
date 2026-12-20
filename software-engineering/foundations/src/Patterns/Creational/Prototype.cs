using System.Collections.Immutable;

namespace Patterns.Creational.Prototype;

// The problem: a new order usually starts as last month's order with one thing changed,
// so the cheapest way to make it is to copy one that exists.

#region pattern-prototype
public sealed class OrderTemplate(string tier, List<string> skus)
{
    public string Tier { get; set; } = tier;
    public List<string> Skus { get; } = skus;

    // The copy owns its own list, so changing the copy cannot change the prototype.
    public OrderTemplate Clone() => new(Tier, [.. Skus]);
}
#endregion

#region pattern-prototype-modern
// A record copies itself with `with`. The copy is shallow, which is safe here only
// because every member is immutable: the two orders may share the array, and neither
// can change it.
public sealed record OrderSnapshot(string Tier, ImmutableArray<string> Skus)
{
    public OrderSnapshot ForTier(string tier) => this with { Tier = tier };

    public OrderSnapshot Adding(string sku) => this with { Skus = Skus.Add(sku) };
}
#endregion
