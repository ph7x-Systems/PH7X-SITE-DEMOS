namespace Patterns.Behavioral.Mediator;

// The problem: controls on a screen that react to each other end up each knowing all the
// others. Here one object holds those reactions. The cart, the coupon box and the
// total know only the mediator.

#region pattern-mediator-colleagues
public interface ICheckoutMediator
{
    void Changed();
}

public sealed class CartPanel(ICheckoutMediator mediator)
{
    public decimal Subtotal { get; private set; }

    public void SetSubtotal(decimal subtotal)
    {
        Subtotal = subtotal;
        mediator.Changed();
    }
}

public sealed class CouponBox(ICheckoutMediator mediator)
{
    public string? Code { get; private set; }

    public void Enter(string code)
    {
        Code = code;
        mediator.Changed();
    }
}

public sealed class TotalLabel
{
    public decimal Shown { get; set; }
}

#endregion

#region pattern-mediator
public sealed class CheckoutScreen : ICheckoutMediator
{
    public CheckoutScreen()
    {
        Cart = new CartPanel(this);
        Coupon = new CouponBox(this);
    }

    public CartPanel Cart { get; }
    public CouponBox Coupon { get; }
    public TotalLabel Total { get; } = new();

    // The one place that knows how the three parts affect each other.
    public void Changed() =>
        Total.Shown = Coupon.Code == "WELCOME10" ? Cart.Subtotal * 0.90m : Cart.Subtotal;
}
#endregion
