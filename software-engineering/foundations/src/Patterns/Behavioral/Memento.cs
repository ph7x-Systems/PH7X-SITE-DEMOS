namespace Patterns.Behavioral.Memento;

// The problem: a cart must be restorable to an earlier moment, and nothing outside the
// cart should be able to read or alter what was saved.

#region pattern-memento
public sealed class Cart
{
    private readonly List<string> _skus = [];
    private string? _coupon;

    public IReadOnlyList<string> Skus => _skus.AsReadOnly();
    public string? Coupon => _coupon;

    public void Add(string sku) => _skus.Add(sku);
    public void Apply(string coupon) => _coupon = coupon;

    public Memento Save() => new([.. _skus], _coupon);

    public void Restore(Memento memento)
    {
        _skus.Clear();
        _skus.AddRange(memento.Skus);
        _coupon = memento.Coupon;
    }

    // Whoever keeps a memento can hold it and hand it back, and nothing else: its
    // contents are visible only inside this assembly.
    public sealed class Memento
    {
        internal Memento(string[] skus, string? coupon)
        {
            Skus = skus;
            Coupon = coupon;
        }

        internal string[] Skus { get; }
        internal string? Coupon { get; }
    }
}
#endregion
