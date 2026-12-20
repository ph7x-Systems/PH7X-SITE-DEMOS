using System.Diagnostics;

namespace Patterns.Behavioral.Visitor;

// The problem: the kinds of item in an order are settled and the things done with them
// keep growing, so each new thing to do is one class and the items stay as they are.

#region pattern-visitor
public interface IItemVisitor<out T>
{
    T VisitGoods(Goods goods);
    T VisitService(Service service);
}

public abstract class Item
{
    public abstract T Accept<T>(IItemVisitor<T> visitor);
}

public sealed class Goods(decimal price, decimal weightKg) : Item
{
    public decimal Price => price;
    public decimal WeightKg => weightKg;
    public override T Accept<T>(IItemVisitor<T> visitor) => visitor.VisitGoods(this);
}

public sealed class Service(decimal price) : Item
{
    public decimal Price => price;
    public override T Accept<T>(IItemVisitor<T> visitor) => visitor.VisitService(this);
}

// A new operation is a new class; Goods and Service do not change.
public sealed class ShippingCost : IItemVisitor<decimal>
{
    public decimal VisitGoods(Goods goods) => goods.WeightKg * 1.50m;
    public decimal VisitService(Service service) => 0m;
}
#endregion

#region pattern-visitor-modern
// Records and a switch expression. The private constructor closes the hierarchy to this
// file, and the operation is one function with no Accept methods. The compiler cannot
// yet prove the hierarchy closed, so the discard arm stays and a new case is found by a
// test, not by the compiler. The classic visitor does give that compile-time check.
public abstract record LineItem
{
    private LineItem() { }

    public sealed record GoodsItem(decimal Price, decimal WeightKg) : LineItem;
    public sealed record ServiceItem(decimal Price) : LineItem;
}

public static class Shipping
{
    public static decimal CostOf(LineItem item) => item switch
    {
        LineItem.GoodsItem goods => goods.WeightKg * 1.50m,
        LineItem.ServiceItem => 0m,
        _ => throw new UnreachableException(),
    };
}
#endregion
