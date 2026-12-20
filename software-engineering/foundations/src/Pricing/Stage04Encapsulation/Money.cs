namespace Pricing.Stage04Encapsulation;

#region stage04-money
// A value type for amounts of money. Arithmetic keeps full precision; rounding is one
// named operation, so the rounding rule exists in exactly one place.
public readonly record struct Money(decimal Amount) : IComparable<Money>
{
    public static readonly Money Zero = new(0m);

    public static Money operator +(Money left, Money right) => new(left.Amount + right.Amount);
    public static Money operator -(Money left, Money right) => new(left.Amount - right.Amount);
    public static Money operator *(Money amount, decimal factor) => new(amount.Amount * factor);

    public static bool operator <(Money left, Money right) => left.Amount < right.Amount;
    public static bool operator >(Money left, Money right) => left.Amount > right.Amount;
    public static bool operator <=(Money left, Money right) => left.Amount <= right.Amount;
    public static bool operator >=(Money left, Money right) => left.Amount >= right.Amount;

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);

    public static Money Min(Money left, Money right) => left <= right ? left : right;

    public Money Rounded() => new(Math.Round(Amount, 2, MidpointRounding.AwayFromZero));
}
#endregion
