using System.Globalization;
using System.Reflection;

namespace Platform.SharedKernel.Tests;

public class MoneyTests
{
    [Fact]
    public void Equality_SameAmountAndCurrency_AreEqual()
    {
        Assert.Equal(new Money(10.5m, "USD"), new Money(10.50m, "USD"));
        Assert.NotEqual(new Money(10m, "USD"), new Money(10m, "BOB"));
        Assert.NotEqual(new Money(10m, "USD"), new Money(11m, "USD"));
    }

    [Fact]
    public void Properties_HaveNoSetters() =>
        Assert.All(typeof(Money).GetProperties(), property => Assert.False(property.CanWrite));

    [Theory]
    [InlineData("")]
    [InlineData("US")]
    [InlineData("USDD")]
    [InlineData("usd")]
    [InlineData("U1D")]
    [InlineData("US ")]
    [InlineData("ÑSD")]
    public void Constructor_InvalidCurrency_Throws(string currency) =>
        Assert.Throws<ArgumentException>(() => new Money(1m, currency));

    [Fact]
    public void Constructor_NullCurrency_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new Money(1m, null!));

    [Fact]
    public void DefaultInstance_WhenUsed_Throws()
    {
        Money money = default;
        var valid = new Money(1m, "USD");

        Assert.Throws<InvalidOperationException>(() => money.Amount);
        Assert.Throws<InvalidOperationException>(() => money.Currency);
        Assert.Throws<InvalidOperationException>(() => money + valid);
        Assert.Throws<InvalidOperationException>(() => valid - money);
        Assert.Throws<InvalidOperationException>(() => money * 2m);
        Assert.Throws<InvalidOperationException>(() => money < valid);
        Assert.Throws<InvalidOperationException>(() => money.Round(2));
        Assert.Throws<InvalidOperationException>(() => money.ToString());
    }

    [Fact]
    public void Arithmetic_SameCurrency_ReturnsResultInThatCurrency()
    {
        var left = new Money(10.25m, "BOB");
        var right = new Money(0.75m, "BOB");

        Assert.Equal(new Money(11m, "BOB"), left + right);
        Assert.Equal(new Money(9.5m, "BOB"), left - right);
        Assert.Equal(left + right, Money.Add(left, right));
        Assert.Equal(left - right, Money.Subtract(left, right));
    }

    [Fact]
    public void Comparison_SameCurrency_ComparesAmounts()
    {
        var low = new Money(1m, "USD");
        var high = new Money(2m, "USD");
        var sameAsLow = new Money(1m, "USD");

        Assert.True(low < high);
        Assert.False(high < low);
        Assert.True(high > low);
        Assert.False(low > high);
        Assert.True(low <= sameAsLow);
        Assert.True(low >= sameAsLow);
        Assert.Equal(0, low.CompareTo(sameAsLow));
    }

    [Fact]
    public void Operations_DifferentCurrencies_Throw()
    {
        var usd = new Money(1m, "USD");
        var bob = new Money(1m, "BOB");

        Assert.Throws<InvalidOperationException>(() => usd + bob);
        Assert.Throws<InvalidOperationException>(() => usd - bob);
        Assert.Throws<InvalidOperationException>(() => usd < bob);
        Assert.Throws<InvalidOperationException>(() => usd > bob);
        Assert.Throws<InvalidOperationException>(() => usd <= bob);
        Assert.Throws<InvalidOperationException>(() => usd >= bob);
        Assert.Throws<InvalidOperationException>(() => usd.CompareTo(bob));
    }

    [Fact]
    public void Multiply_ByDecimal_KeepsCurrency()
    {
        var money = new Money(10m, "BRL");
        var expected = new Money(25m, "BRL");

        Assert.Equal(expected, money * 2.5m);
        Assert.Equal(expected, 2.5m * money);
        Assert.Equal(expected, Money.Multiply(money, 2.5m));
    }

    [Theory]
    [InlineData("2.345", 2, "2.35")]
    [InlineData("-2.345", 2, "-2.35")]
    [InlineData("2.5", 0, "3")]
    [InlineData("-2.5", 0, "-3")]
    public void Round_Midpoint_GoesAwayFromZero(string amount, int decimals, string expected)
    {
        var money = new Money(decimal.Parse(amount, CultureInfo.InvariantCulture), "USD");

        var rounded = money.Round(decimals);

        Assert.Equal(new Money(decimal.Parse(expected, CultureInfo.InvariantCulture), "USD"), rounded);
    }

    [Fact]
    public void Arithmetic_ManyDecimals_IsNotRounded()
    {
        var money = new Money(0.123456789m, "USD");

        Assert.Equal(0.123456789m, money.Amount);
        Assert.Equal(0.246913578m, (money + money).Amount);
        Assert.Equal(0.0123456789m, (money * 0.1m).Amount);
    }

    [Fact]
    public void ToString_CultureWithDecimalComma_UsesInvariantCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NumberDecimalSeparator = ",";
            CultureInfo.CurrentCulture = culture;

            Assert.Equal("-1234,50", (-1234.50m).ToString(CultureInfo.CurrentCulture));
            Assert.Equal("-1234.50 USD", new Money(-1234.50m, "USD").ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void PublicApi_HasNoBinaryFloatingPoint()
    {
        var types = typeof(Money)
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .SelectMany(member => member switch
            {
                MethodInfo method => method.GetParameters().Select(p => p.ParameterType).Append(method.ReturnType),
                ConstructorInfo constructor => constructor.GetParameters().Select(p => p.ParameterType),
                PropertyInfo property => [property.PropertyType],
                _ => [],
            });

        Assert.DoesNotContain(types, type => type == typeof(double) || type == typeof(float));
    }
}
