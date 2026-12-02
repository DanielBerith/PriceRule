using System.Globalization;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.PriceLists;

namespace PriceRule.Domain.Pricing;

/// <summary>The starting price of a line, where it came from, and the price list entry behind it, if any.</summary>
public sealed record ListPrice(PricingRule Source, decimal UnitPrice, PriceList? List, PriceListEntry? Entry)
{
    /// <summary>Customer prices are net: no volume break or promotion applies after them.</summary>
    public bool IsNet => Source == PricingRule.CustomerPrice;
}

/// <summary>
/// Chooses the starting price of a product by precedence: the customer's agreed price, then the price list of
/// the customer's group, then the general price list, then the product's base price. Every candidate is
/// recorded with the reason it was or was not used.
/// </summary>
public static class ListPriceResolver
{
    public static ListPrice Resolve(PricingContext context, Product product, List<RuleDecision> decisions)
    {
        ListPrice? chosen = null;

        var customerPrice = context.Customer is { } customer
            ? context.CustomerPrices.FirstOrDefault(p => p.CustomerId == customer.Id && p.ProductId == product.Id && p.IsValidOn(context.Date))
            : null;
        if (customerPrice is not null)
        {
            chosen = new ListPrice(PricingRule.CustomerPrice, customerPrice.UnitPrice, null, null);
            decisions.Add(RuleDecision.Use(
                PricingRule.CustomerPrice,
                customerPrice.Id,
                context.Customer!.Number,
                customerPrice.UnitPrice,
                $"Price agreed with customer {context.Customer.Number} {customerPrice.Period}. Customer prices take precedence over every price list and are net, so no volume break or promotion applies."));
        }

        if (context.Group is { } group)
        {
            if (context.GroupList is not { } groupList)
            {
                decisions.Add(RuleDecision.Skip(
                    PricingRule.GroupPriceList,
                    group.Id,
                    group.Code,
                    $"No price list for customer group {group.Code} is in force on {Day(context.Date)}."));
            }
            else
            {
                chosen = Consider(PricingRule.GroupPriceList, groupList, product, chosen, decisions, $"the price list of customer group {group.Code}");
            }
        }

        if (context.GeneralList is { } generalList)
        {
            chosen = Consider(PricingRule.GeneralPriceList, generalList, product, chosen, decisions, "the general price list");
        }

        if (chosen is null)
        {
            decisions.Add(RuleDecision.Use(
                PricingRule.BasePrice,
                product.Id,
                product.Sku,
                product.BasePrice,
                "No customer price or price list has a price for this product, so its base price applies."));
            return new ListPrice(PricingRule.BasePrice, product.BasePrice, null, null);
        }

        decisions.Add(RuleDecision.Skip(
            PricingRule.BasePrice,
            product.Id,
            product.Sku,
            $"The base price of {Money.Format(product.BasePrice)} is only used when nothing else has a price; {Describe(chosen.Source)} takes precedence."));
        return chosen;
    }

    private static ListPrice? Consider(
        PricingRule rule,
        PriceList list,
        Product product,
        ListPrice? chosen,
        List<RuleDecision> decisions,
        string description)
    {
        if (list.EntryFor(product.Id) is not { } entry)
        {
            decisions.Add(RuleDecision.Skip(rule, list.Id, list.Code, $"Price list {list.Code}, {description}, has no price for {product.Sku}."));
            return chosen;
        }

        if (chosen is not null)
        {
            decisions.Add(RuleDecision.Skip(
                rule,
                list.Id,
                list.Code,
                $"Price list {list.Code} has {Money.Format(entry.UnitPrice)}, but {Describe(chosen.Source)} takes precedence over {description}."));
            return chosen;
        }

        decisions.Add(RuleDecision.Use(
            rule,
            list.Id,
            list.Code,
            entry.UnitPrice,
            $"Price from price list {list.Code}, {description}, which applies {list.Period}."));
        return new ListPrice(rule, entry.UnitPrice, list, entry);
    }

    internal static string Describe(PricingRule source) => source switch
    {
        PricingRule.CustomerPrice => "the customer price",
        PricingRule.GroupPriceList => "the customer group's price list",
        PricingRule.GeneralPriceList => "the general price list",
        _ => "the base price",
    };

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
