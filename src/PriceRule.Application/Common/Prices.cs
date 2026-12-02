using PriceRule.Domain.Common;

namespace PriceRule.Application.Common;

public static class Prices
{
    /// <summary>Checks a price from a request: more than 0, at most the maximum price, in whole cents.</summary>
    public static ValidationBuilder Price(this ValidationBuilder builder, decimal? value, string field, bool required = true) =>
        value is null
            ? required ? builder.AddError(field, "Required.") : builder
            : builder.Decimal(value, field, 0m, Money.MaxPrice, Money.Decimals);
}
