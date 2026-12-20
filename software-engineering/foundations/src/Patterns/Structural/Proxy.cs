namespace Patterns.Structural.Proxy;

// The problem: the real price source is slow, and its callers should not change to
// avoid calling it. Something stands in front of it. This one is a caching proxy: it
// has the subject's interface and decides when the subject is called.

#region pattern-proxy
public interface IPriceSource
{
    decimal PriceOf(string sku);
}

// The real subject: correct, and expensive to ask.
public sealed class RemotePriceSource : IPriceSource
{
    public int Calls { get; private set; }

    public decimal PriceOf(string sku)
    {
        Calls++;
        return sku.Length * 10m;
    }
}

public sealed class CachingPriceSource(IPriceSource inner) : IPriceSource
{
    private readonly Dictionary<string, decimal> _known = [];

    public decimal PriceOf(string sku)
    {
        if (!_known.TryGetValue(sku, out decimal price))
        {
            price = inner.PriceOf(sku);
            _known[sku] = price;
        }
        return price;
    }
}
#endregion
