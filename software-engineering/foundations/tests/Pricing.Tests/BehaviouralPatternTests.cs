using Patterns.Behavioral.ChainOfResponsibility;
using Patterns.Behavioral.Interpreter;
using Patterns.Behavioral.Mediator;
using Patterns.Behavioral.TemplateMethod;
using Command = Patterns.Behavioral.Command;
using Iterator = Patterns.Behavioral.Iterator;
using Memento = Patterns.Behavioral.Memento;
using Observer = Patterns.Behavioral.Observer;
using State = Patterns.Behavioral.State;
using Strategy = Patterns.Behavioral.Strategy;
using Visitor = Patterns.Behavioral.Visitor;

namespace Pricing.Tests;

public class BehaviouralPatternTests
{
    [Fact]
    public void ChainOfResponsibility_the_request_travels_until_someone_can_approve_it()
    {
        Approver chain = new SalesAssistant();
        chain.Then(new SalesManager());

        Assert.Equal("sales assistant", chain.Approve(0.05m));
        Assert.Equal("sales manager", chain.Approve(0.15m));
        Assert.Equal("rejected", chain.Approve(0.25m));
    }

    [Fact]
    public void Command_a_request_is_an_object_that_can_be_undone()
    {
        Command.Cart cart = new();
        Command.History history = new();

        history.Run(new Command.AddLine(cart, "NOTEBOOK"));
        history.Run(new Command.AddLine(cart, "PEN-SET"));
        history.UndoLast();

        Assert.Equal(["NOTEBOOK"], cart.Skus);
        history.UndoLast();
        history.UndoLast();
        Assert.Empty(cart.Skus);
    }

    [Fact]
    public void Command_and_a_pair_of_delegates_leave_the_cart_in_the_same_state()
    {
        Command.Cart classic = new(), modern = new();
        Command.History history = new();
        Command.DelegateHistory delegates = new();

        foreach (string sku in new[] { "NOTEBOOK", "PEN-SET" })
        {
            history.Run(new Command.AddLine(classic, sku));
            delegates.Run(() => modern.Skus.Add(sku), () => modern.Skus.Remove(sku));
        }
        history.UndoLast();
        delegates.UndoLast();

        Assert.Equal(classic.Skus, modern.Skus);
        Assert.Equal(["NOTEBOOK"], modern.Skus);
    }

    [Fact]
    public void Interpreter_a_rule_tree_is_evaluated_against_a_basket()
    {
        // (subtotal >= 1000 and tier = Gold) or not (subtotal >= 50)
        IRule rule = new Or(
            new And(new SubtotalAtLeast(1000m), new TierIs("Gold")),
            new Not(new SubtotalAtLeast(50m)));

        Assert.True(rule.Interpret(new Basket(1000m, "Gold")));
        Assert.False(rule.Interpret(new Basket(1000m, "Silver")));
        Assert.False(rule.Interpret(new Basket(999.99m, "Gold")));
        Assert.True(rule.Interpret(new Basket(49.99m, "Standard")));
    }

    private static readonly Iterator.Basket IteratedBasket = new(
        new Iterator.Line("A", 10m), new Iterator.Line("B", 250m), new Iterator.Line("C", 99m), new Iterator.Line("D", 100.01m));

    [Fact]
    public void Iterator_walks_the_matching_lines_without_exposing_the_storage()
    {
        Iterator.Basket.IIterator iterator = IteratedBasket.LinesOver(100m);

        List<string> skus = [];
        while (iterator.MoveNext()) skus.Add(iterator.Current.Sku);

        Assert.Equal(["B", "D"], skus);
        Assert.False(IteratedBasket.LinesOver(1000m).MoveNext());
    }

    [Fact]
    public void Iterator_and_yield_return_visit_the_same_lines()
    {
        Iterator.Basket.IIterator iterator = IteratedBasket.LinesOver(50m);
        List<Iterator.Line> classic = [];
        while (iterator.MoveNext()) classic.Add(iterator.Current);

        Assert.Equal(classic, IteratedBasket.EnumerateOver(50m));
        Assert.Equal(3, classic.Count);
    }

    [Fact]
    public void Mediator_the_parts_affect_each_other_only_through_the_mediator()
    {
        CheckoutScreen screen = new();

        screen.Cart.SetSubtotal(200.00m);
        Assert.Equal(200.00m, screen.Total.Shown);

        screen.Coupon.Enter("WELCOME10");
        Assert.Equal(180.00m, screen.Total.Shown);

        screen.Cart.SetSubtotal(300.00m);
        Assert.Equal(270.00m, screen.Total.Shown);
    }

    [Fact]
    public void Memento_a_saved_state_is_restored_exactly()
    {
        Memento.Cart cart = new();
        cart.Add("NOTEBOOK");
        Memento.Cart.Memento saved = cart.Save();

        cart.Add("PEN-SET");
        cart.Apply("WELCOME10");
        cart.Restore(saved);

        Assert.Equal(["NOTEBOOK"], cart.Skus);
        Assert.Null(cart.Coupon);
        Assert.DoesNotContain(typeof(Memento.Cart.Memento).GetMembers(), member => member.Name is "Skus" or "Coupon");
    }

    private sealed class Recorder : Observer.IPriceObserver
    {
        public List<(string Sku, decimal Price)> Seen { get; } = [];
        public void PriceChanged(string sku, decimal newPrice) => Seen.Add((sku, newPrice));
    }

    [Fact]
    public void Observer_attached_observers_are_told_and_detached_ones_are_not()
    {
        Observer.Product product = new("NOTEBOOK", 25.00m);
        Recorder first = new(), second = new();
        product.Attach(first);
        product.Attach(second);

        product.SetPrice(27.50m);
        product.Detach(second);
        product.SetPrice(30.00m);

        Assert.Equal([("NOTEBOOK", 27.50m), ("NOTEBOOK", 30.00m)], first.Seen);
        Assert.Equal([("NOTEBOOK", 27.50m)], second.Seen);
        Assert.Equal(30.00m, product.Price);
    }

    [Fact]
    public void Observer_and_a_language_event_deliver_the_same_notifications()
    {
        Observer.Product classic = new("NOTEBOOK", 25.00m);
        Recorder recorder = new();
        classic.Attach(recorder);

        Observer.ObservableProduct modern = new("NOTEBOOK", 25.00m);
        List<(string Sku, decimal Price)> heard = [];
        modern.PriceChanged += (_, change) => heard.Add((change.Sku, change.NewPrice));

        foreach (decimal price in new[] { 27.50m, 30.00m })
        {
            classic.SetPrice(price);
            modern.SetPrice(price);
        }

        Assert.Equal(recorder.Seen, heard);
        Assert.Equal(2, heard.Count);
    }

    [Fact]
    public void State_what_an_order_may_do_depends_on_its_state()
    {
        State.Order order = new();
        Assert.Equal("placed", order.Status);
        Assert.Throws<InvalidOperationException>(order.Ship);

        order.Pay();
        order.Ship();
        Assert.Equal("shipped", order.Status);
        Assert.Throws<InvalidOperationException>(order.Cancel);

        State.Order cancelled = new();
        cancelled.Cancel();
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Throws<InvalidOperationException>(cancelled.Pay);
    }

    [Fact]
    public void Strategy_the_algorithm_is_chosen_by_the_caller()
    {
        Assert.Equal(107.50m, new Strategy.Checkout(new Strategy.StandardShipping()).Total(100.00m));
        Assert.Equal(200.00m, new Strategy.Checkout(new Strategy.StandardShipping()).Total(200.00m));
        Assert.Equal(215.00m, new Strategy.Checkout(new Strategy.ExpressShipping()).Total(200.00m));
    }

    [Theory]
    [InlineData(100.00)]
    [InlineData(199.99)]
    [InlineData(200.00)]
    public void Strategy_and_a_func_give_the_same_totals(double amount)
    {
        decimal subtotal = (decimal)amount;

        Assert.Equal(
            new Strategy.Checkout(new Strategy.StandardShipping()).Total(subtotal),
            new Strategy.FuncCheckout(Strategy.Shipping.Standard).Total(subtotal));
        Assert.Equal(
            new Strategy.Checkout(new Strategy.ExpressShipping()).Total(subtotal),
            new Strategy.FuncCheckout(Strategy.Shipping.Express).Total(subtotal));
    }

    [Fact]
    public void TemplateMethod_subclasses_supply_the_steps_and_the_base_class_the_order()
    {
        Assert.Equal("Domestic: net 100.00, tax 23.00, total 123.00", new DomesticSummary().Render(100.00m));
        Assert.Equal("Export: net 100.00, tax 0.00, total 100.00", new ExportSummary().Render(100.00m));
    }

    [Fact]
    public void TemplateMethod_and_composition_with_a_delegate_render_the_same_text()
    {
        ComposedSummary domestic = new("Domestic", net => Math.Round(net * 0.23m, 2, MidpointRounding.AwayFromZero));
        ComposedSummary export = new("Export", _ => 0m);

        Assert.Equal(new DomesticSummary().Render(101.50m), domestic.Render(101.50m));
        Assert.Equal(new ExportSummary().Render(101.50m), export.Render(101.50m));
    }

    [Fact]
    public void Visitor_a_new_operation_is_added_without_changing_the_items()
    {
        Visitor.Item[] items = [new Visitor.Goods(25.00m, 2m), new Visitor.Service(80.00m), new Visitor.Goods(5.00m, 0.5m)];

        // 2 kg x 1.50 + 0 + 0.5 kg x 1.50 = 3.75.
        Assert.Equal(3.75m, items.Sum(item => item.Accept(new Visitor.ShippingCost())));
    }

    [Fact]
    public void Visitor_and_a_switch_expression_over_records_give_the_same_cost()
    {
        Visitor.Item[] classic = [new Visitor.Goods(25.00m, 2m), new Visitor.Service(80.00m)];
        Visitor.LineItem[] modern = [new Visitor.LineItem.GoodsItem(25.00m, 2m), new Visitor.LineItem.ServiceItem(80.00m)];

        Assert.Equal(
            classic.Select(item => item.Accept(new Visitor.ShippingCost())),
            modern.Select(Visitor.Shipping.CostOf));
    }
}
