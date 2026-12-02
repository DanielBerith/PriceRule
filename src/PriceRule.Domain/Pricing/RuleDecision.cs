namespace PriceRule.Domain.Pricing;

/// <summary>The kinds of pricing rule, in the order the quote applies them.</summary>
public enum PricingRule
{
    /// <summary>A price agreed with the customer. Highest precedence, and net: nothing else applies after it.</summary>
    CustomerPrice,

    /// <summary>The price list of the customer's group.</summary>
    GroupPriceList,

    /// <summary>The general price list for every customer.</summary>
    GeneralPriceList,

    /// <summary>The product's own price, used when no customer price or price list has one.</summary>
    BasePrice,

    /// <summary>A lower price list price for a larger quantity on the line.</summary>
    VolumeBreak,

    /// <summary>A discount on the price after any volume break.</summary>
    Promotion,
}

/// <summary>
/// One rule the quote looked at for a line: whether it was applied, and why. <see cref="UnitPrice"/> is the unit
/// price once an applied rule has been taken into account.
/// </summary>
public sealed record RuleDecision(
    PricingRule Rule,
    int RuleId,
    string Reference,
    bool Applied,
    string Reason,
    decimal? UnitPrice = null)
{
    public static RuleDecision Use(PricingRule rule, int ruleId, string reference, decimal unitPrice, string reason) =>
        new(rule, ruleId, reference, true, reason, unitPrice);

    public static RuleDecision Skip(PricingRule rule, int ruleId, string reference, string reason) =>
        new(rule, ruleId, reference, false, reason);
}
