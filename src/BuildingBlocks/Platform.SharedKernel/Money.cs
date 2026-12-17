using System.Globalization;

namespace Platform.SharedKernel;

/// <summary>
/// An amount with its ISO 4217 currency code. Only the code format is checked here. Amounts are never rounded
/// implicitly. Misuse (bad currency, mixed currencies, <c>default</c> instance) is a caller bug and throws.
/// </summary>
public readonly record struct Money(decimal Amount, string Currency) : IComparable<Money>
{
    private readonly decimal _amount = Amount;
    private readonly string? _currency = Validated(Currency);

    public decimal Amount => _currency is null ? throw Uninitialized() : _amount;

    public string Currency => _currency ?? throw Uninitialized();

    public static Money operator +(Money left, Money right) =>
        new(left.Amount + right.Amount, SharedCurrency(left, right));

    public static Money operator -(Money left, Money right) =>
        new(left.Amount - right.Amount, SharedCurrency(left, right));

    public static Money operator *(Money money, decimal factor) => new(money.Amount * factor, money.Currency);

    public static Money operator *(decimal factor, Money money) => money * factor;

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public static Money Add(Money left, Money right) => left + right;

    public static Money Subtract(Money left, Money right) => left - right;

    public static Money Multiply(Money money, decimal factor) => money * factor;

    public int CompareTo(Money other)
    {
        _ = SharedCurrency(this, other);
        return Amount.CompareTo(other.Amount);
    }

    /// <summary>Rounds to <paramref name="decimals"/> places, midpoints away from zero.</summary>
    public Money Round(int decimals) => new(Math.Round(Amount, decimals, MidpointRounding.AwayFromZero), Currency);

    /// <summary>Invariant text form, for example <c>-10.50 USD</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Amount} {Currency}");

    private static string Validated(string currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return currency is [>= 'A' and <= 'Z', >= 'A' and <= 'Z', >= 'A' and <= 'Z']
            ? currency
            : throw new ArgumentException("Currency must be three uppercase ASCII letters.", nameof(currency));
    }

    private static string SharedCurrency(Money left, Money right) =>
        left.Currency == right.Currency
            ? left.Currency
            : throw new InvalidOperationException($"Currencies differ: {left.Currency} and {right.Currency}.");

    private static InvalidOperationException Uninitialized() => new("Money was not initialized with a currency.");
}
