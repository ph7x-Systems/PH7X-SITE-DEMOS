namespace Patterns.Behavioral.Observer;

// The problem: several parts of a program care that a product's price changed, and the
// product should not carry a list of their names.

#region pattern-observer
public interface IPriceObserver
{
    void PriceChanged(string sku, decimal newPrice);
}

public sealed class Product(string sku, decimal price)
{
    private readonly List<IPriceObserver> _observers = [];

    public decimal Price => price;

    public void Attach(IPriceObserver observer) => _observers.Add(observer);
    public void Detach(IPriceObserver observer) => _observers.Remove(observer);

    public void SetPrice(decimal newPrice)
    {
        price = newPrice;
        foreach (IPriceObserver observer in _observers.ToArray())
        {
            observer.PriceChanged(sku, newPrice);
        }
    }
}
#endregion

#region pattern-observer-modern
// An event is the observer pattern as a language feature: += attaches, -= detaches and
// the delegate keeps the list. For a stream of values over time, with completion and
// errors, the base library offers IObservable<T> and IObserver<T> with the same shape.
public sealed record PriceChange(string Sku, decimal NewPrice);

public sealed class ObservableProduct(string sku, decimal price)
{
    public event EventHandler<PriceChange>? PriceChanged;

    public decimal Price => price;

    public void SetPrice(decimal newPrice)
    {
        price = newPrice;
        PriceChanged?.Invoke(this, new PriceChange(sku, newPrice));
    }
}
#endregion
