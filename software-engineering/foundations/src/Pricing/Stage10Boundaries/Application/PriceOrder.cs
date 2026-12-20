using Pricing.Stage09Domain;
using Pricing.Stage10Boundaries.Domain;

namespace Pricing.Stage10Boundaries.Application;

#region stage10-ports
// Ports: what the use case needs from the outside world, stated in the application's
// own terms and in domain types. The application owns these interfaces; adapters
// implement them. That ownership is what makes the dependency point inward.
public interface IOrderRepository
{
    Order? Find(OrderId id);
    void Save(OrderId id, Order order);
}

public interface ITaxRateProvider
{
    Percentage CurrentRate();
}

public interface IQuoteJournal
{
    void Record(OrderId id, Quote quote);
}
#endregion

#region stage10-use-case
public sealed class OrderNotFoundException(OrderId id) : Exception($"Order '{id}' was not found.");

// The use case: one thing the system does for its user, from input to result. It
// sequences the work and delegates every decision to the domain and every effect to a
// port. It can be read, and tested, without a database, a network or a clock.
public sealed class PriceOrder(
    IOrderRepository orders,
    ITaxRateProvider taxRates,
    IQuoteJournal journal,
    DiscountPolicy discounts)
{
    public Quote Execute(OrderId id)
    {
        Order order = orders.Find(id) ?? throw new OrderNotFoundException(id);
        Quote quote = order.Price(discounts, taxRates.CurrentRate());
        journal.Record(id, quote);
        return quote;
    }
}
#endregion
