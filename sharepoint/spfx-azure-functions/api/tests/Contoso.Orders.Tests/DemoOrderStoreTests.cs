using Contoso.Orders.Orders;
using Microsoft.Extensions.Time.Testing;

namespace Contoso.Orders.Tests;

public sealed class DemoOrderStoreTests
{
    private readonly DemoOrderStore store = new(new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero)));

    [Fact]
    public async Task The_same_owner_always_gets_the_same_three_orders()
    {
        var first = await store.ListForOwnerAsync(Entra.UserObjectId, CancellationToken.None);
        var second = await store.ListForOwnerAsync(Entra.UserObjectId.ToUpperInvariant(), CancellationToken.None);

        Assert.Equal(3, first.Count);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Orders_are_dated_back_from_today() =>
        Assert.Equal(
            [new DateOnly(2026, 12, 12), new DateOnly(2026, 12, 5), new DateOnly(2026, 11, 28)],
            (await store.ListForOwnerAsync(Entra.UserObjectId, CancellationToken.None)).Select(o => o.Placed));

    [Fact]
    public async Task A_cancelled_request_reads_nothing() =>
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            store.ListForOwnerAsync(Entra.UserObjectId, new CancellationToken(canceled: true)));
}
