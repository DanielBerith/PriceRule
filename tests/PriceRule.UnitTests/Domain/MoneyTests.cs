using PriceRule.Domain.Common;

namespace PriceRule.UnitTests.Domain;

public class MoneyTests
{
    [Theory]
    [InlineData("0.125", "0.13")]
    [InlineData("0.124", "0.12")]
    [InlineData("2.005", "2.01")]
    [InlineData("-0.125", "-0.13")]
    public void Rounds_to_cents_with_halves_away_from_zero(string amount, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Money.Round(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1000000.01")]
    public void A_price_must_be_above_zero_and_at_most_the_maximum(string value)
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Money.Price(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), "The price"));

        Assert.Equal("invalid_price", exception.Code);
        Assert.Equal("The price must be more than 0 and at most 1000000.00.", exception.Message);
    }

    [Fact]
    public void A_price_is_in_whole_cents()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Money.Price(1.005m, "The price"));

        Assert.Equal("The price can have at most 2 decimals.", exception.Message);
    }

    [Fact]
    public void A_valid_price_is_returned_unchanged()
    {
        Assert.Equal(0.01m, Money.Price(0.01m, "The price"));
        Assert.Equal(Money.MaxPrice, Money.Price(Money.MaxPrice, "The price"));
    }

    [Fact]
    public void Formats_with_two_decimals_and_a_point() => Assert.Equal("1234.50", Money.Format(1234.5m));
}
