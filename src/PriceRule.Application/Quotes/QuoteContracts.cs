using PriceRule.Application.Common;
using PriceRule.Domain.Pricing;

namespace PriceRule.Application.Quotes;

public sealed record QuoteLineRequest(int? ProductId, string? Sku, int? Quantity);

public sealed record QuoteRequest(int? CustomerId, DateOnly? Date, IReadOnlyList<QuoteLineRequest>? Lines);

public sealed record ProductPriceQuery(int? CustomerId = null, int? Quantity = null, DateOnly? Date = null);

public sealed record RuleDecisionDto(PricingRule Rule, int RuleId, string Reference, bool Applied, string Reason, decimal? UnitPrice)
{
    public static RuleDecisionDto From(RuleDecision decision) => new(
        decision.Rule,
        decision.RuleId,
        decision.Reference,
        decision.Applied,
        decision.Reason,
        decision.UnitPrice);
}

public sealed record QuoteLineDto(
    int LineNumber,
    int ProductId,
    string Sku,
    string ProductName,
    int Quantity,
    decimal BasePrice,
    PricingRule PriceSource,
    decimal ListUnitPrice,
    decimal UnitPrice,
    decimal NetUnitPrice,
    decimal GrossAmount,
    decimal DiscountAmount,
    decimal NetAmount,
    string Summary,
    IReadOnlyList<RuleDecisionDto> Rules)
{
    public static QuoteLineDto From(PricedLine line) => new(
        line.LineNumber,
        line.Product.Id,
        line.Product.Sku,
        line.Product.Name,
        line.Quantity,
        line.Product.BasePrice,
        line.PriceSource,
        line.ListUnitPrice,
        line.UnitPrice,
        line.NetUnitPrice,
        line.GrossAmount,
        line.DiscountAmount,
        line.NetAmount,
        line.Summary,
        line.Rules.Select(RuleDecisionDto.From).ToList());
}

public sealed record QuoteDto(
    DateOnly Date,
    int? CustomerId,
    string? CustomerNumber,
    int? CustomerGroupId,
    string? CustomerGroupCode,
    int LineCount,
    int Quantity,
    decimal GrossTotal,
    decimal DiscountTotal,
    decimal NetTotal,
    IReadOnlyList<string> RulesApplied,
    IReadOnlyList<QuoteLineDto> Lines);

internal static class QuoteRules
{
    public static ValidationBuilder Lines(this ValidationBuilder builder, IReadOnlyList<QuoteLineRequest>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return builder.AddError("lines", "Required.");
        }

        builder.Must(lines.Count <= QuoteCalculator.MaxLines, "lines", $"Can have at most {QuoteCalculator.MaxLines} items.");
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line is null)
            {
                builder.AddError($"lines[{i}]", "Required.");
                continue;
            }

            builder
                .Must((line.ProductId is null) != string.IsNullOrWhiteSpace(line.Sku), $"lines[{i}]", "Give either productId or sku.")
                .Id(line.ProductId, $"lines[{i}].productId", required: false)
                .Optional(line.Sku, $"lines[{i}].sku", Domain.Catalogue.Product.SkuMaxLength)
                .Required(line.Quantity, $"lines[{i}].quantity")
                .Range(line.Quantity, $"lines[{i}].quantity", 1, QuoteCalculator.MaxQuantity);
        }

        return builder;
    }
}
