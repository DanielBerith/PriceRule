using PriceRule.Domain.Common;

namespace PriceRule.Domain.PriceLists;

/// <summary>The price of one product on a price list, with its volume breaks.</summary>
public sealed class PriceListEntry
{
    private PriceListEntry()
    {
    }

    internal PriceListEntry(int productId, decimal unitPrice, IEnumerable<VolumeBreak> breaks)
    {
        ProductId = productId;
        Change(unitPrice, breaks);
    }

    public int ProductId { get; private set; }

    public decimal UnitPrice { get; private set; }

    public IReadOnlyList<VolumeBreak> Breaks { get; private set; } = [];

    /// <summary>The unit price for a quantity, and the volume break that gave it, if any.</summary>
    public (decimal UnitPrice, VolumeBreak? Break) PriceFor(int quantity)
    {
        var applied = VolumeBreaks.For(Breaks, quantity);
        return (applied?.UnitPrice ?? UnitPrice, applied);
    }

    internal void Change(decimal unitPrice, IEnumerable<VolumeBreak> breaks)
    {
        UnitPrice = Money.Price(unitPrice, "The unit price");
        Breaks = VolumeBreaks.Validate(UnitPrice, breaks);
    }
}
