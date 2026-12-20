namespace Pricing.Host;

#region host-sample-orders
public sealed record SampleOrder(string Name, OrderData Order);

public static class SampleOrders
{
    public const decimal TaxRate = 0.23m;

    public static IReadOnlyList<SampleOrder> All { get; } =
    [
        // No discount, shipping charged: 99.90 + 7.50 + 24.70 tax = 132.10.
        new("small", new OrderData(
            [new("NOTEBOOK", 25.00m, 2), new("PEN-SET", 49.90m, 1)],
            CustomerTier.Standard, IsFirstOrder: false)),

        // Three discounts below the cap: 2,000.00 less 100 + 60 + 200 = 1,640.00; total 2,017.20.
        new("mixed", new OrderData(
            [new("DESK", 450.00m, 4), new("LAMP", 100.00m, 2)],
            CustomerTier.Silver, IsFirstOrder: true, CouponCode: "WELCOME10")),

        // 27% of discounts capped at 20%: 6,000.00 less 1,200.00 = 4,800.00; total 5,904.00.
        new("capped", new OrderData(
            [new("WORKSTATION", 2000.00m, 3)],
            CustomerTier.Gold, IsFirstOrder: true, CouponCode: "WELCOME10")),
    ];
}
#endregion
