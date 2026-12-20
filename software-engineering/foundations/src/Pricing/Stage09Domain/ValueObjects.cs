using System.Globalization;

namespace Pricing.Stage09Domain;

// Value objects: small immutable types that are equal when their values are equal and
// that cannot hold a value the domain forbids. Invalid input is rejected by exception,
// and the exception is always DomainException.

#region stage09-domain-exception
public sealed class DomainException(string message) : Exception(message);
#endregion

#region stage09-money
public readonly record struct Money : IComparable<Money>
{
    private Money(decimal amount) => Amount = amount;

    public decimal Amount { get; }

    public static Money Zero => new(0m);
    public static Money Of(decimal amount) => new(amount);

    public static Money operator +(Money left, Money right) => new(left.Amount + right.Amount);
    public static Money operator -(Money left, Money right) => new(left.Amount - right.Amount);
    public static bool operator <(Money left, Money right) => left.Amount < right.Amount;
    public static bool operator >(Money left, Money right) => left.Amount > right.Amount;
    public static bool operator <=(Money left, Money right) => left.Amount <= right.Amount;
    public static bool operator >=(Money left, Money right) => left.Amount >= right.Amount;

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);
    public static Money Min(Money left, Money right) => left <= right ? left : right;

    public Money Times(Quantity quantity) => new(Amount * quantity.Value);
    public Money Times(decimal factor) => new(Amount * factor);

    // The currency's rounding rule: two decimals, midpoints away from zero.
    public Money Rounded() => new(Math.Round(Amount, 2, MidpointRounding.AwayFromZero));

    public override string ToString() => Amount.ToString("0.00", CultureInfo.InvariantCulture);
}
#endregion

#region stage09-percentage
public sealed record Percentage
{
    private Percentage(decimal fraction) => Fraction = fraction;

    public decimal Fraction { get; }

    public static Percentage Zero { get; } = new(0m);

    public static Percentage Of(decimal percent) => FromFraction(percent / 100m);

    public static Percentage FromFraction(decimal fraction) =>
        fraction is < 0m or > 1m
            ? throw new DomainException("A percentage lies between 0 and 100.")
            : new Percentage(fraction);

    // A percentage of an amount is itself an amount of money, so it is rounded here.
    public Money AppliedTo(Money amount) => amount.Times(Fraction).Rounded();
}
#endregion

#region stage09-quantity
public sealed record Quantity
{
    private Quantity(int value) => Value = value;

    public int Value { get; }

    public static Quantity Of(int value) =>
        value < 1 ? throw new DomainException("A quantity is at least 1.") : new Quantity(value);
}
#endregion

#region stage09-coupon
public sealed record Coupon
{
    public static readonly Coupon Welcome10 = new("WELCOME10");

    private Coupon(string code) => Code = code;

    public string Code { get; }

    // No code is not an error: it is the absence of a coupon. An unknown code is.
    public static Coupon? Parse(string? code) => code switch
    {
        null or "" => null,
        "WELCOME10" => Welcome10,
        _ => throw new DomainException($"Unknown coupon '{code}'."),
    };
}
#endregion
