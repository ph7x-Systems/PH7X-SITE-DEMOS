using System.Security.Cryptography;
using System.Text;

namespace Contoso.Orders.Orders;

public sealed record Order(string Id, string Title, string Status, decimal Total, string Currency, DateOnly Placed);

/// <summary>Where the caller's orders come from. Replace the demonstration store with your own.</summary>
public interface IOrderStore
{
    Task<IReadOnlyList<Order>> ListForOwnerAsync(string ownerObjectId, CancellationToken cancellationToken);
}

/// <summary>
/// Demonstration data: three orders for each caller, derived from the caller's object ID so that two
/// users see different orders and the same user always sees the same ones. No store is read.
/// </summary>
public sealed class DemoOrderStore(TimeProvider time) : IOrderStore
{
    private static readonly string[] Titles = ["Laptop dock", "Conference headset", "Monitor arm", "Keyboard", "Webcam"];
    private static readonly string[] Statuses = ["Placed", "Shipped", "Delivered"];

    public Task<IReadOnlyList<Order>> ListForOwnerAsync(string ownerObjectId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes(ownerObjectId.ToLowerInvariant()));
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        IReadOnlyList<Order> orders =
        [
            .. Enumerable.Range(0, 3).Select(i => new Order(
                Id: $"SO-{Convert.ToHexString(seed, i * 2, 2)}{i + 1}",
                Title: Titles[seed[10 + i] % Titles.Length],
                Status: Statuses[i],
                Total: 20m + seed[20 + i],
                Currency: "EUR",
                Placed: today.AddDays(-7 * (i + 1)))),
        ];
        return Task.FromResult(orders);
    }
}
