namespace Patterns.Behavioral.State;

// The problem: the same request means different things at different moments. What an
// order may do next depends on where it is, and each place is a class.

#region pattern-state
public sealed class Order
{
    private IOrderState _state = new Placed();

    public string Status => _state.Name;

    public void Pay() => _state = _state.Pay();
    public void Ship() => _state = _state.Ship();
    public void Cancel() => _state = _state.Cancel();
}

public interface IOrderState
{
    string Name { get; }
    IOrderState Pay();
    IOrderState Ship();
    IOrderState Cancel();
}

public sealed class Placed : IOrderState
{
    public string Name => "placed";
    public IOrderState Pay() => new Paid();
    public IOrderState Ship() => throw new InvalidOperationException("An order is paid before it ships.");
    public IOrderState Cancel() => new Cancelled();
}

public sealed class Paid : IOrderState
{
    public string Name => "paid";
    public IOrderState Pay() => this;
    public IOrderState Ship() => new Shipped();
    public IOrderState Cancel() => new Cancelled();
}

public sealed class Shipped : IOrderState
{
    public string Name => "shipped";
    public IOrderState Pay() => this;
    public IOrderState Ship() => this;
    public IOrderState Cancel() => throw new InvalidOperationException("A shipped order cannot be cancelled.");
}
#endregion

#region pattern-state-cancelled
public sealed class Cancelled : IOrderState
{
    public string Name => "cancelled";
    public IOrderState Pay() => throw new InvalidOperationException("A cancelled order cannot be paid.");
    public IOrderState Ship() => throw new InvalidOperationException("A cancelled order cannot ship.");
    public IOrderState Cancel() => this;
}
#endregion
