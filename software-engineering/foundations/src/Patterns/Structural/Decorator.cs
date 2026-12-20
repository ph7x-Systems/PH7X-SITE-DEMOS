namespace Patterns.Structural.Decorator;

// The problem: a price gets optional adjustments in combinations nobody can list in
// advance, so each adjustment wraps a pricer and is itself a pricer.

#region pattern-decorator
public interface IPricer
{
    decimal Price(decimal subtotal);
}

public sealed class BasePricer : IPricer
{
    public decimal Price(decimal subtotal) => subtotal;
}

public sealed class WithDiscount(IPricer inner, decimal rate) : IPricer
{
    public decimal Price(decimal subtotal) => inner.Price(subtotal) * (1m - rate);
}

public sealed class WithTax(IPricer inner, decimal rate) : IPricer
{
    public decimal Price(decimal subtotal) => inner.Price(subtotal) * (1m + rate);
}
#endregion

#region pattern-decorator-modern
// A pipeline of delegates, the shape of web middleware. Each step receives the next
// step and returns a function that does its own work before calling it.
public static class Pipeline
{
    public static Func<decimal, decimal> Build(params Func<Func<decimal, decimal>, Func<decimal, decimal>>[] steps)
    {
        Func<decimal, decimal> pipeline = amount => amount;
        for (int i = steps.Length - 1; i >= 0; i--)
        {
            pipeline = steps[i](pipeline);
        }
        return pipeline;
    }

    public static Func<Func<decimal, decimal>, Func<decimal, decimal>> Discount(decimal rate) =>
        next => amount => next(amount * (1m - rate));

    public static Func<Func<decimal, decimal>, Func<decimal, decimal>> Tax(decimal rate) =>
        next => amount => next(amount * (1m + rate));
}
#endregion
