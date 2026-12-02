namespace PriceRule.Domain.Promotions;

public enum DiscountType
{
    /// <summary>A percentage off the unit price.</summary>
    Percentage,

    /// <summary>A fixed amount off each unit.</summary>
    FixedAmount,
}

public enum PromotionTarget
{
    AllProducts,
    Category,
    Products,
}

/// <summary>What a promotion gives, when, and to which products and customers.</summary>
public sealed record PromotionTerms(
    string Name,
    DiscountType DiscountType,
    decimal Value,
    DateOnly StartsOn,
    DateOnly EndsOn,
    bool IsExclusive,
    PromotionTarget Target,
    int? CategoryId = null,
    IReadOnlyList<int>? ProductIds = null,
    int? CustomerGroupId = null,
    int MinQuantity = 1);
