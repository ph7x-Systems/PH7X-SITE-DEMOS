namespace Patterns.Creational.FactoryMethod;

// The problem: a base class knows when a discount is needed and not which one, so it
// leaves that one decision to the classes that derive from it.

public interface IDiscount { decimal For(decimal subtotal); }

public sealed class NoDiscount : IDiscount
{
    public decimal For(decimal subtotal) => 0m;
}

public sealed class PercentageDiscount(decimal rate) : IDiscount
{
    public decimal For(decimal subtotal) => subtotal * rate;
}

#region pattern-factory-method
public abstract class Checkout
{
    // The factory method: the base class uses a discount without knowing which one.
    protected abstract IDiscount CreateDiscount();

    public decimal Total(decimal subtotal) => subtotal - CreateDiscount().For(subtotal);
}

public sealed class StandardCheckout : Checkout
{
    protected override IDiscount CreateDiscount() => new NoDiscount();
}

public sealed class GoldCheckout : Checkout
{
    protected override IDiscount CreateDiscount() => new PercentageDiscount(0.07m);
}
#endregion

#region pattern-factory-method-modern
// A Func is a factory. The decision that needed a subclass is now an argument, and one
// class serves every tier.
public sealed class FuncCheckout(Func<IDiscount> createDiscount)
{
    public decimal Total(decimal subtotal) => subtotal - createDiscount().For(subtotal);
}
#endregion
