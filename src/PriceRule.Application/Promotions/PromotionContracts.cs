using PriceRule.Application.Common;
using PriceRule.Domain.Common;
using PriceRule.Domain.Promotions;

namespace PriceRule.Application.Promotions;

public sealed record PromotionDto(
    int Id,
    string Code,
    string Name,
    DiscountType DiscountType,
    decimal Value,
    string Description,
    DateOnly StartsOn,
    DateOnly EndsOn,
    bool IsExclusive,
    PromotionTarget Target,
    int? CategoryId,
    IReadOnlyList<int> ProductIds,
    int? CustomerGroupId,
    int MinQuantity,
    PromotionStatus Status,
    IReadOnlyList<PromotionStatus> AllowedTransitions,
    bool AppliesToday,
    string? ActivatedBy,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    string? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    DateTimeOffset CreatedAt)
{
    public static PromotionDto From(Promotion promotion, DateOnly today) => new(
        promotion.Id,
        promotion.Code,
        promotion.Name,
        promotion.DiscountType,
        promotion.Value,
        promotion.Describe(),
        promotion.StartsOn,
        promotion.EndsOn,
        promotion.IsExclusive,
        promotion.Target,
        promotion.CategoryId,
        promotion.ProductIds,
        promotion.CustomerGroupId,
        promotion.MinQuantity,
        promotion.Status,
        promotion.AllowedTransitions,
        promotion.AppliesOn(today),
        promotion.ActivatedBy,
        promotion.ActivatedAt,
        promotion.StartedAt,
        promotion.EndedAt,
        promotion.CancelledBy,
        promotion.CancelledAt,
        promotion.CancellationReason,
        promotion.CreatedAt);
}

public sealed record CreatePromotionRequest(
    string? Code,
    string? Name,
    DiscountType? DiscountType,
    decimal? Value,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    PromotionTarget? Target,
    bool? IsExclusive = null,
    int? CategoryId = null,
    IReadOnlyList<int>? ProductIds = null,
    int? CustomerGroupId = null,
    int? MinQuantity = null);

public sealed record UpdatePromotionRequest(
    string? Name,
    DiscountType? DiscountType,
    decimal? Value,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    PromotionTarget? Target,
    bool? IsExclusive = null,
    int? CategoryId = null,
    IReadOnlyList<int>? ProductIds = null,
    int? CustomerGroupId = null,
    int? MinQuantity = null);

public sealed record CancelPromotionRequest(string? Reason);

public sealed record PromotionQuery(
    string? Search = null,
    PromotionStatus? Status = null,
    DiscountType? DiscountType = null,
    PromotionTarget? Target = null,
    bool? IsExclusive = null,
    int? CustomerGroupId = null,
    int? CategoryId = null,
    DateOnly? RunsOn = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record ScheduleRunDto(DateOnly Date, IReadOnlyList<string> Started, IReadOnlyList<string> Ended);

internal static class PromotionRules
{
    public static ValidationBuilder Terms(this ValidationBuilder builder, UpdatePromotionRequest request)
    {
        builder
            .Required(request.Name, "name", Promotion.NameMaxLength)
            .Required(request.DiscountType, "discountType")
            .Defined(request.DiscountType, "discountType")
            .Required(request.Value, "value")
            .Required(request.StartsOn, "startsOn")
            .Date(request.StartsOn, "startsOn")
            .Required(request.EndsOn, "endsOn")
            .Date(request.EndsOn, "endsOn")
            .DateRange(request.StartsOn, request.EndsOn, "endsOn", "startsOn")
            .Required(request.Target, "target")
            .Defined(request.Target, "target")
            .Id(request.CategoryId, "categoryId", required: false)
            .Ids(request.ProductIds, "productIds", Promotion.MaxProducts)
            .Id(request.CustomerGroupId, "customerGroupId", required: false)
            .Range(request.MinQuantity, "minQuantity", 1, Promotion.MaxMinQuantity);

        if (request.StartsOn is { } start && request.EndsOn is { } end && end >= start)
        {
            builder.Must(end.DayNumber - start.DayNumber + 1 <= Promotion.MaxSpanDays, "endsOn", $"A promotion can run for at most {Promotion.MaxSpanDays} days.");
        }

        if (request.DiscountType == Domain.Promotions.DiscountType.Percentage)
        {
            builder.Decimal(request.Value, "value", 0m, Promotion.MaxPercentage, 2);
        }
        else
        {
            builder.Price(request.Value, "value", required: false);
        }

        switch (request.Target)
        {
            case PromotionTarget.AllProducts:
                builder
                    .Must(request.CategoryId is null, "categoryId", "Must be empty when the target is AllProducts.")
                    .Must(request.ProductIds is not { Count: > 0 }, "productIds", "Must be empty when the target is AllProducts.");
                break;
            case PromotionTarget.Category:
                builder
                    .Must(request.CategoryId is not null, "categoryId", "Required when the target is Category.")
                    .Must(request.ProductIds is not { Count: > 0 }, "productIds", "Must be empty when the target is Category.");
                break;
            case PromotionTarget.Products:
                builder
                    .Must(request.ProductIds is { Count: > 0 }, "productIds", "Required when the target is Products.")
                    .Must(request.CategoryId is null, "categoryId", "Must be empty when the target is Products.");
                break;
        }

        return builder;
    }

    public static PromotionTerms ToTerms(this UpdatePromotionRequest request) => new(
        request.Name!,
        request.DiscountType!.Value,
        request.Value!.Value,
        request.StartsOn!.Value,
        request.EndsOn!.Value,
        request.IsExclusive ?? false,
        request.Target!.Value,
        request.CategoryId,
        request.ProductIds,
        request.CustomerGroupId,
        request.MinQuantity ?? 1);

    public static UpdatePromotionRequest WithoutCode(this CreatePromotionRequest request) => new(
        request.Name,
        request.DiscountType,
        request.Value,
        request.StartsOn,
        request.EndsOn,
        request.Target,
        request.IsExclusive,
        request.CategoryId,
        request.ProductIds,
        request.CustomerGroupId,
        request.MinQuantity);
}
