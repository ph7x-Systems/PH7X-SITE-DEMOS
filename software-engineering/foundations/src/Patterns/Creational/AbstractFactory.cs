namespace Patterns.Creational.AbstractFactory;

// The problem: some objects only make sense together, and the code that uses them should
// not have to know which set it was handed.
// Here a market is a family: its tax rule and its shipping rule belong together, and a
// checkout must never mix the rules of two markets.

#region pattern-abstract-factory
public interface ITaxRule { decimal TaxOn(decimal amount); }
public interface IShippingRule { decimal ShippingFor(decimal subtotal); }

public interface IMarketFactory
{
    ITaxRule CreateTaxRule();
    IShippingRule CreateShippingRule();
}

public sealed class DomesticMarket : IMarketFactory
{
    public ITaxRule CreateTaxRule() => new FlatTax(0.23m);
    public IShippingRule CreateShippingRule() => new FlatShipping(7.50m);
}

public sealed class ExportMarket : IMarketFactory
{
    public ITaxRule CreateTaxRule() => new FlatTax(0m);
    public IShippingRule CreateShippingRule() => new FlatShipping(25.00m);
}

public sealed class Checkout(IMarketFactory market)
{
    private readonly ITaxRule _tax = market.CreateTaxRule();
    private readonly IShippingRule _shipping = market.CreateShippingRule();

    public decimal Total(decimal subtotal)
    {
        decimal shipped = subtotal + _shipping.ShippingFor(subtotal);
        return shipped + _tax.TaxOn(shipped);
    }
}

internal sealed class FlatTax(decimal rate) : ITaxRule
{
    public decimal TaxOn(decimal amount) => amount * rate;
}

internal sealed class FlatShipping(decimal fee) : IShippingRule
{
    public decimal ShippingFor(decimal subtotal) => fee;
}
#endregion
