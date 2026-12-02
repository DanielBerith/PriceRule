using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;

namespace PriceRule.Domain.Pricing;

public sealed record BasketLine(Product Product, int Quantity);

/// <summary>
/// A priced line. <see cref="ListUnitPrice"/> is the starting price chosen by precedence,
/// <see cref="UnitPrice"/> the price after any volume break and <see cref="NetUnitPrice"/> the price after
/// promotions. The discount is everything taken off the list price.
/// </summary>
public sealed record PricedLine(
    int LineNumber,
    Product Product,
    int Quantity,
    PricingRule PriceSource,
    decimal ListUnitPrice,
    decimal UnitPrice,
    decimal NetUnitPrice,
    IReadOnlyList<RuleDecision> Rules)
{
    public decimal GrossAmount => ListUnitPrice * Quantity;

    public decimal NetAmount => NetUnitPrice * Quantity;

    public decimal DiscountAmount => GrossAmount - NetAmount;

    public IEnumerable<RuleDecision> AppliedRules => Rules.Where(r => r.Applied);

    /// <summary>The applied rules in order with the unit price each left, for example "GEN-2026 12.00, then SPRING10 10.80".</summary>
    public string Summary => string.Join(", then ", AppliedRules.Select(r => $"{r.Reference} {Money.Format(r.UnitPrice!.Value)}"));
}

public sealed record PricedBasket(DateOnly Date, IReadOnlyList<PricedLine> Lines)
{
    public int Quantity => Lines.Sum(l => l.Quantity);

    public decimal GrossTotal => Lines.Sum(l => l.GrossAmount);

    public decimal DiscountTotal => Lines.Sum(l => l.DiscountAmount);

    public decimal NetTotal => Lines.Sum(l => l.NetAmount);
}

/// <summary>
/// Prices a basket for a customer on a date. Each line gets its starting price by precedence (customer price,
/// group price list, general price list, base price), then the volume break of that price list, then
/// promotions. Every rule considered is reported with the reason it did or did not apply.
/// </summary>
public static class QuoteCalculator
{
    public const int MaxLines = 100;
    public const int MaxQuantity = 100_000;

    public static PricedBasket Quote(PricingContext context, IReadOnlyList<BasketLine> lines)
    {
        if (lines.Count == 0 || lines.Count > MaxLines)
        {
            throw new BusinessRuleException("invalid_basket", $"A basket has between 1 and {MaxLines} lines.");
        }

        if (lines.GroupBy(l => l.Product.Id).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new BusinessRuleException("duplicate_product", $"Product {repeated.First().Product.Sku} is on more than one line; put the whole quantity on one line.");
        }

        context.Customer?.EnsureActive();
        return new PricedBasket(context.Date, lines.Select((line, index) => PriceLine(context, line, index + 1)).ToList());
    }

    public static PricedLine PriceLine(PricingContext context, BasketLine line, int lineNumber)
    {
        var product = line.Product;
        product.EnsureActive();
        Guard.Range(line.Quantity, "The quantity", 1, MaxQuantity);

        var decisions = new List<RuleDecision>();
        var listPrice = ListPriceResolver.Resolve(context, product, decisions);
        var unitPrice = ApplyVolumeBreak(listPrice, line.Quantity, decisions);
        var netUnitPrice = PromotionSelector.Apply(context, product, line.Quantity, listPrice, unitPrice, decisions);
        return new PricedLine(lineNumber, product, line.Quantity, listPrice.Source, listPrice.UnitPrice, unitPrice, netUnitPrice, decisions);
    }

    private static decimal ApplyVolumeBreak(ListPrice listPrice, int quantity, List<RuleDecision> decisions)
    {
        if (listPrice is not { List: { } list, Entry: { } entry } || entry.Breaks.Count == 0)
        {
            return listPrice.UnitPrice;
        }

        var (unitPrice, applied) = entry.PriceFor(quantity);
        if (applied is not null)
        {
            decisions.Add(RuleDecision.Use(
                PricingRule.VolumeBreak,
                list.Id,
                $"{list.Code} from {applied.MinQuantity}",
                unitPrice,
                $"From {applied.MinQuantity} units price list {list.Code} has {Money.Format(applied.UnitPrice)} instead of {Money.Format(entry.UnitPrice)}; the line has {quantity}."));
        }

        if (entry.Breaks.FirstOrDefault(b => b.MinQuantity > quantity) is { } next)
        {
            decisions.Add(RuleDecision.Skip(
                PricingRule.VolumeBreak,
                list.Id,
                $"{list.Code} from {next.MinQuantity}",
                $"From {next.MinQuantity} units the price would be {Money.Format(next.UnitPrice)}; the line has {quantity}."));
        }

        return unitPrice;
    }
}
