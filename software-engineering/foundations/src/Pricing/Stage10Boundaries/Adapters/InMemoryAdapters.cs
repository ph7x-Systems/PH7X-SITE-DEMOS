using Pricing.Stage09Domain;
using Pricing.Stage10Boundaries.Application;
using Pricing.Stage10Boundaries.Domain;

namespace Pricing.Stage10Boundaries.Adapters;

// Adapters: the outermost ring. Each one implements a port with a particular technology,
// here plain memory. A database or an HTTP client would live in this namespace too, and
// neither the use case nor the domain would change.

#region stage10-adapters
public sealed class InMemoryOrderRepository : IOrderRepository
{
    private readonly Dictionary<OrderId, Order> _orders = [];

    public Order? Find(OrderId id) => _orders.GetValueOrDefault(id);

    public void Save(OrderId id, Order order) => _orders[id] = order;
}

public sealed class FixedTaxRateProvider(decimal rate) : ITaxRateProvider
{
    // The adapter translates a raw number into the domain's type; an invalid rate is
    // rejected by the domain, at the boundary, before any price is computed.
    public Percentage CurrentRate() => Percentage.FromFraction(rate);
}

public sealed class InMemoryQuoteJournal : IQuoteJournal
{
    private readonly List<(OrderId Id, Quote Quote)> _entries = [];

    public IReadOnlyList<(OrderId Id, Quote Quote)> Entries => _entries.AsReadOnly();

    public void Record(OrderId id, Quote quote) => _entries.Add((id, quote));
}
#endregion
