namespace Patterns.Structural.Facade;

// The problem: placing an order touches stock, payment and shipping, and the caller
// should make one call and not learn three classes.

public sealed class Stock
{
    private readonly Dictionary<string, int> _onHand = new() { ["NOTEBOOK"] = 5 };

    public bool Reserve(string sku, int quantity)
    {
        if (_onHand.GetValueOrDefault(sku) < quantity) return false;
        _onHand[sku] -= quantity;
        return true;
    }
}

public sealed class Catalogue
{
    public decimal PriceOf(string sku) => sku == "NOTEBOOK" ? 25.00m : throw new KeyNotFoundException(sku);
}

public sealed class Payments
{
    public decimal Charged { get; private set; }

    public void Charge(decimal amount) => Charged += amount;
}

#region pattern-facade
public sealed record Receipt(bool Accepted, decimal Total);

// The caller places an order. It does not learn that stock is reserved before the price
// is looked up, or that payment comes last.
public sealed class OrderDesk(Stock stock, Catalogue catalogue, Payments payments)
{
    public Receipt Place(string sku, int quantity)
    {
        if (!stock.Reserve(sku, quantity))
        {
            return new Receipt(Accepted: false, Total: 0m);
        }

        decimal total = catalogue.PriceOf(sku) * quantity;
        payments.Charge(total);
        return new Receipt(Accepted: true, total);
    }
}
#endregion
