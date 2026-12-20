namespace Pricing;

// The data every stage is given and the result every stage returns. These types hold no
// behaviour on purpose: stages 00 to 03 and 08 work on them directly, and later stages
// replace the input with types that protect their own invariants.

#region shared-contracts
public enum CustomerTier { Standard, Silver, Gold }

public sealed record OrderLineData(string Sku, decimal UnitPrice, int Quantity);

public sealed record OrderData(
    IReadOnlyList<OrderLineData> Lines,
    CustomerTier Tier,
    bool IsFirstOrder,
    string? CouponCode = null);

public sealed record DiscountLine(string Name, decimal Amount);

public sealed record PriceBreakdown(
    decimal Subtotal,
    IReadOnlyList<DiscountLine> Discounts,
    decimal TotalDiscount,
    decimal Shipping,
    decimal Tax,
    decimal Total);
#endregion
