using System.Globalization;

namespace PriceRule.Domain.Common;

/// <summary>Amounts in the one currency the engine prices in, kept to cents.</summary>
public static class Money
{
    public const decimal MaxPrice = 1_000_000m;
    public const int Decimals = 2;

    public static decimal Round(decimal amount) => Math.Round(amount, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>Checks a price: more than zero, at most <see cref="MaxPrice"/>, in whole cents.</summary>
    public static decimal Price(decimal value, string field)
    {
        if (value <= 0 || value > MaxPrice)
        {
            throw new BusinessRuleException("invalid_price", $"{field} must be more than 0 and at most {Format(MaxPrice)}.");
        }

        if (Round(value) != value)
        {
            throw new BusinessRuleException("invalid_price", $"{field} can have at most {Decimals} decimals.");
        }

        return value;
    }

    public static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
