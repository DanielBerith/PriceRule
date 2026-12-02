using PriceRule.Domain.Common;

namespace PriceRule.Domain.PriceLists;

/// <summary>A lower unit price from <see cref="MinQuantity"/> units on one order line.</summary>
public sealed record VolumeBreak(int MinQuantity, decimal UnitPrice);

public static class VolumeBreaks
{
    public const int MaxBreaks = 10;
    public const int MaxQuantity = 100_000;

    /// <summary>
    /// Checks the breaks of a price and returns them ordered by quantity. Each starts at 2 units or more, at a
    /// different quantity, and is cheaper than the price for fewer units.
    /// </summary>
    public static IReadOnlyList<VolumeBreak> Validate(decimal unitPrice, IEnumerable<VolumeBreak> breaks)
    {
        var ordered = breaks.OrderBy(b => b.MinQuantity).ToList();
        if (ordered.Count > MaxBreaks)
        {
            throw new BusinessRuleException("too_many_breaks", $"A price can have at most {MaxBreaks} volume breaks.");
        }

        var previousPrice = unitPrice;
        var previousQuantity = 1;
        foreach (var item in ordered)
        {
            if (item.MinQuantity < 2 || item.MinQuantity > MaxQuantity)
            {
                throw new BusinessRuleException("invalid_break_quantity", $"A volume break starts at between 2 and {MaxQuantity} units.");
            }

            if (item.MinQuantity == previousQuantity)
            {
                throw new BusinessRuleException("duplicate_break", $"There is more than one volume break from {item.MinQuantity} units.");
            }

            Money.Price(item.UnitPrice, $"The price from {item.MinQuantity} units");
            if (item.UnitPrice >= previousPrice)
            {
                throw new BusinessRuleException(
                    "break_price_not_lower",
                    $"The price from {item.MinQuantity} units ({Money.Format(item.UnitPrice)}) must be lower than the price for fewer units ({Money.Format(previousPrice)}).");
            }

            previousPrice = item.UnitPrice;
            previousQuantity = item.MinQuantity;
        }

        return ordered;
    }

    /// <summary>The break that applies to a quantity: the one with the highest starting quantity reached.</summary>
    public static VolumeBreak? For(IEnumerable<VolumeBreak> breaks, int quantity) =>
        breaks.Where(b => quantity >= b.MinQuantity).MaxBy(b => b.MinQuantity);
}
