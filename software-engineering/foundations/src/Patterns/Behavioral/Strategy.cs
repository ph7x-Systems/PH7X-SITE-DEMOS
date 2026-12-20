namespace Patterns.Behavioral.Strategy;

// The problem: shipping is charged in more than one way, and the checkout should not
// contain a branch for each. The rule is passed in.

#region pattern-strategy
public interface IShippingStrategy
{
    decimal CostFor(decimal subtotal);
}

public sealed class StandardShipping : IShippingStrategy
{
    public decimal CostFor(decimal subtotal) => subtotal >= 200m ? 0m : 7.50m;
}

public sealed class ExpressShipping : IShippingStrategy
{
    public decimal CostFor(decimal subtotal) => 15.00m;
}

public sealed class Checkout(IShippingStrategy shipping)
{
    public decimal Total(decimal subtotal) => subtotal + shipping.CostFor(subtotal);
}
#endregion

#region pattern-strategy-modern
// A strategy with one method is a function. The interface and its two classes become
// two methods, and the context takes a Func.
public static class Shipping
{
    public static decimal Standard(decimal subtotal) => subtotal >= 200m ? 0m : 7.50m;
    public static decimal Express(decimal subtotal) => 15.00m;
}

public sealed class FuncCheckout(Func<decimal, decimal> shippingCost)
{
    public decimal Total(decimal subtotal) => subtotal + shippingCost(subtotal);
}
#endregion
