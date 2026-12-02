using System.Globalization;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Promotions;

namespace PriceRule.Domain.Pricing;

/// <summary>
/// Chooses the promotions for one line. A promotion is eligible when it runs on the quote date, targets the
/// product, is open to the customer's group and the line has its minimum quantity. Combinable promotions stack:
/// percentages first, largest first, each on the price left by the one before, then fixed amounts. An exclusive
/// promotion applies on its own, and only when it gives more than the combinable ones together; of several
/// exclusive promotions the one with the largest discount wins, the oldest on a tie.
/// </summary>
public static class PromotionSelector
{
    public static decimal Apply(PricingContext context, Product product, int quantity, ListPrice listPrice, decimal unitPrice, List<RuleDecision> decisions)
    {
        var candidates = context.Promotions
            .Where(p => p.Targets(product.Id, product.CategoryId))
            .OrderBy(p => p.Id)
            .ToList();
        if (listPrice.IsNet)
        {
            foreach (var promotion in candidates)
            {
                decisions.Add(Skip(promotion, "The line is priced at the customer's agreed price, which is net, so promotions do not apply."));
            }

            return unitPrice;
        }

        var eligible = new List<Promotion>();
        foreach (var promotion in candidates)
        {
            if (Ineligibility(promotion, context, quantity) is { } reason)
            {
                decisions.Add(Skip(promotion, reason));
            }
            else
            {
                eligible.Add(promotion);
            }
        }

        var combined = Stack(eligible.Where(p => !p.IsExclusive), unitPrice);
        var combinedDiscount = unitPrice - (combined.Count > 0 ? combined[^1].After : unitPrice);
        var exclusive = eligible
            .Where(p => p.IsExclusive)
            .Select(p => (Promotion: p, Discount: p.DiscountOn(unitPrice)))
            .OrderByDescending(x => x.Discount)
            .ThenBy(x => x.Promotion.Id)
            .ToList();

        if (exclusive.Count > 0 && exclusive[0].Discount > combinedDiscount)
        {
            var (best, discount) = exclusive[0];
            decisions.Add(RuleDecision.Use(
                PricingRule.Promotion,
                best.Id,
                best.Code,
                unitPrice - discount,
                $"{Terms(best, context)}. Exclusive, so it applies on its own: {Money.Format(discount)} off {Money.Format(unitPrice)}."));
            foreach (var step in combined)
            {
                decisions.Add(Skip(
                    step.Promotion,
                    $"Exclusive promotion {best.Code} takes {Money.Format(discount)} off each unit, more than the {Money.Format(combinedDiscount)} the combinable promotions give together, and cannot be combined with them."));
            }

            foreach (var (other, otherDiscount) in exclusive.Skip(1))
            {
                decisions.Add(Skip(other, LosingExclusive(best, discount, otherDiscount)));
            }

            return unitPrice - discount;
        }

        foreach (var step in combined)
        {
            decisions.Add(step.Discount == 0
                ? Skip(step.Promotion, $"The unit price is already {Money.Format(step.Before)}, so there is nothing left to take off.")
                : RuleDecision.Use(
                    PricingRule.Promotion,
                    step.Promotion.Id,
                    step.Promotion.Code,
                    step.After,
                    $"{Terms(step.Promotion, context)}. Combinable with other promotions: {Money.Format(step.Discount)} off {Money.Format(step.Before)}."));
        }

        foreach (var (other, otherDiscount) in exclusive)
        {
            decisions.Add(Skip(
                other,
                $"Exclusive promotion {other.Code} would take {Money.Format(otherDiscount)} off each unit; the combinable promotions take {Money.Format(combinedDiscount)} together, at least as much, so they are used instead."));
        }

        return unitPrice - combinedDiscount;
    }

    /// <summary>Why a targeted promotion does not apply to the line, or null when it does.</summary>
    public static string? Ineligibility(Promotion promotion, PricingContext context, int quantity)
    {
        if (promotion.Status == PromotionStatus.Draft)
        {
            return $"Promotion {promotion.Code} is a draft and has not been published.";
        }

        if (promotion.Status == PromotionStatus.Cancelled)
        {
            return $"Promotion {promotion.Code} was cancelled.";
        }

        if (!promotion.AppliesOn(context.Date))
        {
            return $"Promotion {promotion.Code} runs from {Day(promotion.StartsOn)} to {Day(promotion.EndsOn)}, not on {Day(context.Date)}.";
        }

        if (!promotion.IsFor(context.Customer?.CustomerGroupId))
        {
            return $"Promotion {promotion.Code} is only for customer group {context.GroupCode(promotion.CustomerGroupId!.Value)}.";
        }

        if (quantity < promotion.MinQuantity)
        {
            return $"Promotion {promotion.Code} needs at least {promotion.MinQuantity} units on the line; this line has {quantity}.";
        }

        return null;
    }

    private static List<StackStep> Stack(IEnumerable<Promotion> combinable, decimal unitPrice)
    {
        var steps = new List<StackStep>();
        var price = unitPrice;
        foreach (var promotion in combinable
            .OrderBy(p => p.DiscountType == DiscountType.Percentage ? 0 : 1)
            .ThenByDescending(p => p.Value)
            .ThenBy(p => p.Id))
        {
            var discount = promotion.DiscountOn(price);
            steps.Add(new StackStep(promotion, price, discount, price - discount));
            price -= discount;
        }

        return steps;
    }

    private static string LosingExclusive(Promotion best, decimal bestDiscount, decimal discount) => bestDiscount > discount
        ? $"Only one exclusive promotion applies; {best.Code} takes {Money.Format(bestDiscount)} off each unit against {Money.Format(discount)} for this one."
        : $"Only one exclusive promotion applies; {best.Code} takes as much off and was set up first.";

    private static string Terms(Promotion promotion, PricingContext context)
    {
        var target = promotion.Target switch
        {
            PromotionTarget.AllProducts => "all products",
            PromotionTarget.Category => $"category {context.CategoryCode(promotion.CategoryId!.Value)}",
            _ => "selected products",
        };
        var group = promotion.CustomerGroupId is { } groupId ? $", customer group {context.GroupCode(groupId)} only" : string.Empty;
        var minimum = promotion.MinQuantity > 1 ? $", from {promotion.MinQuantity} units" : string.Empty;
        return $"Promotion {promotion.Code}: {promotion.Describe()}, {target}{group}{minimum}, {Day(promotion.StartsOn)} to {Day(promotion.EndsOn)}";
    }

    private static RuleDecision Skip(Promotion promotion, string reason) =>
        RuleDecision.Skip(PricingRule.Promotion, promotion.Id, promotion.Code, reason);

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record StackStep(Promotion Promotion, decimal Before, decimal Discount, decimal After);
}
