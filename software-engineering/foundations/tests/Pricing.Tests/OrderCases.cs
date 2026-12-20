namespace Pricing.Tests;

// The one table every stage is run against. Each expected value was computed by hand
// from the rules, and the arithmetic is written above the case. Nothing here was copied
// from the output of the code under test.
//
// Legend: S subtotal, V volume, L loyalty, C coupon, D total discount, A = S - D,
// Sh shipping, T tax, Tot total. Tax rate 0.23 unless the case says otherwise.

public sealed record OrderCase(string Name, OrderData Order, decimal TaxRate, PriceBreakdown Expected)
{
    public override string ToString() => Name;
}

public static class OrderCases
{
    private const string Welcome = "WELCOME10";

    public static IReadOnlyList<OrderCase> All { get; } =
    [
        #region test-table-single-discounts
        // S = 2 x 25.00 + 1 x 49.90 = 99.90. No discount. A = 99.90 < 200 so Sh = 7.50.
        // T = 107.40 x 0.23 = 24.702 -> 24.70. Tot = 107.40 + 24.70 = 132.10.
        Case("no discount", CustomerTier.Standard, false, null, 0.23m, [(25.00m, 2), (49.90m, 1)],
            subtotal: 99.90m, volume: 0m, loyalty: 0m, coupon: 0m, discount: 0m,
            shipping: 7.50m, tax: 24.70m, total: 132.10m),

        // S = 4 x 300.00 = 1,200.00. V = 5% = 60.00. A = 1,140.00. Sh = 0.
        // T = 1,140.00 x 0.23 = 262.20. Tot = 1,402.20.
        Case("volume discount alone", CustomerTier.Standard, false, null, 0.23m, [(300.00m, 4)],
            1200.00m, 60.00m, 0m, 0m, 60.00m, 0m, 262.20m, 1402.20m),

        // S = 500.00. L = 3% = 15.00. A = 485.00. T = 485.00 x 0.23 = 111.55. Tot = 596.55.
        Case("silver loyalty alone", CustomerTier.Silver, false, null, 0.23m, [(500.00m, 1)],
            500.00m, 0m, 15.00m, 0m, 15.00m, 0m, 111.55m, 596.55m),

        // S = 500.00. L = 7% = 35.00. A = 465.00. T = 465.00 x 0.23 = 106.95. Tot = 571.95.
        Case("gold loyalty alone", CustomerTier.Gold, false, null, 0.23m, [(500.00m, 1)],
            500.00m, 0m, 35.00m, 0m, 35.00m, 0m, 106.95m, 571.95m),

        // S = 500.00, first order. C = 10% = 50.00. A = 450.00. T = 103.50. Tot = 553.50.
        Case("coupon alone on a first order", CustomerTier.Standard, true, Welcome, 0.23m, [(500.00m, 1)],
            500.00m, 0m, 0m, 50.00m, 50.00m, 0m, 103.50m, 553.50m),
        #endregion

        #region test-table-volume-thresholds
        // S = 1,000.00, exactly at the threshold. V = 5% = 50.00. A = 950.00.
        // T = 950.00 x 0.23 = 218.50. Tot = 1,168.50.
        Case("volume threshold at 1000.00", CustomerTier.Standard, false, null, 0.23m, [(1000.00m, 1)],
            1000.00m, 50.00m, 0m, 0m, 50.00m, 0m, 218.50m, 1168.50m),

        // S = 999.99, one cent below. V = 0. A = 999.99.
        // T = 999.99 x 0.23 = 229.9977 -> 230.00. Tot = 1,229.99.
        Case("volume threshold one cent below 1000.00", CustomerTier.Standard, false, null, 0.23m, [(999.99m, 1)],
            999.99m, 0m, 0m, 0m, 0m, 0m, 230.00m, 1229.99m),

        // S = 5,000.00, exactly at the threshold. V = 10% = 500.00. A = 4,500.00.
        // T = 4,500.00 x 0.23 = 1,035.00. Tot = 5,535.00.
        Case("volume threshold at 5000.00", CustomerTier.Standard, false, null, 0.23m, [(2500.00m, 2)],
            5000.00m, 500.00m, 0m, 0m, 500.00m, 0m, 1035.00m, 5535.00m),

        // S = 4,999.99, one cent below. V = 5% = 249.9995 -> 250.00. A = 4,749.99.
        // T = 4,749.99 x 0.23 = 1,092.4977 -> 1,092.50. Tot = 5,842.49.
        Case("volume threshold one cent below 5000.00", CustomerTier.Standard, false, null, 0.23m, [(4999.99m, 1)],
            4999.99m, 250.00m, 0m, 0m, 250.00m, 0m, 1092.50m, 5842.49m),
        #endregion

        #region test-table-cap
        // S = 4 x 450.00 + 2 x 100.00 = 2,000.00, Silver, first order, coupon.
        // V = 100.00, L = 60.00, C = 200.00, sum 360.00 (18%). Cap = 400.00. D = 360.00.
        // A = 1,640.00. T = 1,640.00 x 0.23 = 377.20. Tot = 2,017.20.
        Case("discounts add up below the cap", CustomerTier.Silver, true, Welcome, 0.23m, [(450.00m, 4), (100.00m, 2)],
            2000.00m, 100.00m, 60.00m, 200.00m, 360.00m, 0m, 377.20m, 2017.20m),

        // S = 5,000.00, Standard, first order, coupon. V = 500.00, C = 500.00, sum 1,000.00,
        // which is exactly the cap of 20%. D = 1,000.00. A = 4,000.00. T = 920.00. Tot = 4,920.00.
        Case("cap exactly reached", CustomerTier.Standard, true, Welcome, 0.23m, [(1250.00m, 4)],
            5000.00m, 500.00m, 0m, 500.00m, 1000.00m, 0m, 920.00m, 4920.00m),

        // S = 3 x 2,000.00 = 6,000.00, Gold, first order, coupon.
        // V = 600.00, L = 420.00, C = 600.00, sum 1,620.00 (27%). Cap = 1,200.00. D = 1,200.00.
        // A = 4,800.00. T = 4,800.00 x 0.23 = 1,104.00. Tot = 5,904.00.
        Case("cap exceeded", CustomerTier.Gold, true, Welcome, 0.23m, [(2000.00m, 3)],
            6000.00m, 600.00m, 420.00m, 600.00m, 1200.00m, 0m, 1104.00m, 5904.00m),
        #endregion

        #region test-table-shipping-boundary
        // S = 206.19, Silver. L = 6.1857 -> 6.19. A = 200.00, exactly the threshold: Sh = 0.
        // T = 200.00 x 0.23 = 46.00. Tot = 246.00.
        Case("free shipping at exactly 200.00 after discount", CustomerTier.Silver, false, null, 0.23m, [(206.19m, 1)],
            206.19m, 0m, 6.19m, 0m, 6.19m, 0m, 46.00m, 246.00m),

        // S = 206.18, Silver. L = 6.1854 -> 6.19. A = 199.99, one cent below: Sh = 7.50.
        // T = 207.49 x 0.23 = 47.7227 -> 47.72. Tot = 207.49 + 47.72 = 255.21.
        Case("shipping charged one cent below 200.00 after discount", CustomerTier.Silver, false, null, 0.23m, [(206.18m, 1)],
            206.18m, 0m, 6.19m, 0m, 6.19m, 7.50m, 47.72m, 255.21m),
        #endregion

        #region test-table-rounding
        // Each case puts one amount exactly on a midpoint whose last kept digit is even,
        // so rounding away from zero and rounding to even give different answers.

        // S = 101.50, Silver. L = 3.045 -> 3.05 (to even would give 3.04). A = 98.45. Sh = 7.50.
        // T = 105.95 x 0.23 = 24.3685 -> 24.37. Tot = 105.95 + 24.37 = 130.32.
        Case("midpoint in the loyalty discount (silver)", CustomerTier.Silver, false, null, 0.23m, [(101.50m, 1)],
            101.50m, 0m, 3.05m, 0m, 3.05m, 7.50m, 24.37m, 130.32m),

        // S = 101.50, Gold. L = 7.105 -> 7.11 (to even would give 7.10). A = 94.39. Sh = 7.50.
        // T = 101.89 x 0.23 = 23.4347 -> 23.43. Tot = 101.89 + 23.43 = 125.32.
        Case("midpoint in the loyalty discount (gold)", CustomerTier.Gold, false, null, 0.23m, [(101.50m, 1)],
            101.50m, 0m, 7.11m, 0m, 7.11m, 7.50m, 23.43m, 125.32m),

        // S = 201.50, no discount. A = 201.50, Sh = 0.
        // T = 201.50 x 0.23 = 46.345 -> 46.35 (to even would give 46.34). Tot = 247.85.
        Case("midpoint in the tax", CustomerTier.Standard, false, null, 0.23m, [(201.50m, 1)],
            201.50m, 0m, 0m, 0m, 0m, 0m, 46.35m, 247.85m),

        // S = 1,000.50. V = 5% = 50.025 -> 50.03 (to even would give 50.02). A = 950.47.
        // T = 950.47 x 0.23 = 218.6081 -> 218.61. Tot = 950.47 + 218.61 = 1,169.08.
        Case("midpoint in the volume discount", CustomerTier.Standard, false, null, 0.23m, [(1000.50m, 1)],
            1000.50m, 50.03m, 0m, 0m, 50.03m, 0m, 218.61m, 1169.08m),
        #endregion

        #region test-table-other
        // S = 500.00, NOT a first order, coupon WELCOME10: valid code, no discount, no error.
        // A = 500.00. T = 115.00. Tot = 615.00.
        Case("coupon on an order that is not the first", CustomerTier.Standard, false, Welcome, 0.23m, [(500.00m, 1)],
            500.00m, 0m, 0m, 0m, 0m, 0m, 115.00m, 615.00m),

        // S = 99.90, tax rate 0. Sh = 7.50. T = 0. Tot = 107.40.
        Case("tax rate zero", CustomerTier.Standard, false, null, 0m, [(25.00m, 2), (49.90m, 1)],
            99.90m, 0m, 0m, 0m, 0m, 7.50m, 0m, 107.40m),

        // S = 3 x 199.99 + 10 x 45.00 + 1 x 0.03 = 599.97 + 450.00 + 0.03 = 1,050.00, Gold.
        // V = 5% = 52.50, L = 7% = 73.50, sum 126.00 (12%). Cap = 210.00. D = 126.00.
        // A = 924.00. T = 924.00 x 0.23 = 212.52. Tot = 1,136.52.
        Case("several lines, volume and gold", CustomerTier.Gold, false, null, 0.23m,
            [(199.99m, 3), (45.00m, 10), (0.03m, 1)],
            1050.00m, 52.50m, 73.50m, 0m, 126.00m, 0m, 212.52m, 1136.52m),

        // An empty coupon code means no coupon. Same order and result as "no discount".
        Case("empty coupon code is no coupon", CustomerTier.Standard, true, "", 0.23m, [(25.00m, 2), (49.90m, 1)],
            99.90m, 0m, 0m, 0m, 0m, 7.50m, 24.70m, 132.10m),
        #endregion
    ];

    public static OrderCase Named(string name) => All.Single(orderCase => orderCase.Name == name);

    private static OrderCase Case(
        string name, CustomerTier tier, bool firstOrder, string? couponCode, decimal taxRate,
        (decimal UnitPrice, int Quantity)[] lines,
        decimal subtotal, decimal volume, decimal loyalty, decimal coupon, decimal discount,
        decimal shipping, decimal tax, decimal total) =>
        new(name,
            new OrderData(
                [.. lines.Select((line, index) => new OrderLineData($"SKU-{index + 1}", line.UnitPrice, line.Quantity))],
                tier, firstOrder, couponCode),
            taxRate,
            new PriceBreakdown(
                subtotal,
                [new("volume", volume), new("loyalty", loyalty), new("coupon", coupon)],
                discount, shipping, tax, total));
}
