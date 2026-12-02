using PriceRule.Application.Common;
using PriceRule.Domain.PriceLists;

namespace PriceRule.Application.PriceLists;

public sealed record VolumeBreakDto(int MinQuantity, decimal UnitPrice);

public sealed record PriceListEntryDto(
    int ProductId,
    string Sku,
    string ProductName,
    decimal UnitPrice,
    decimal BasePrice,
    IReadOnlyList<VolumeBreakDto> Breaks);

public sealed record PriceListSummaryDto(
    int Id,
    string Code,
    string Name,
    int? CustomerGroupId,
    string? CustomerGroupCode,
    bool IsGeneral,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    PriceListStatus Status,
    bool IsInForceToday,
    int EntryCount,
    DateTimeOffset CreatedAt);

public sealed record PriceListDto(
    int Id,
    string Code,
    string Name,
    int? CustomerGroupId,
    string? CustomerGroupCode,
    bool IsGeneral,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    PriceListStatus Status,
    IReadOnlyList<PriceListStatus> AllowedTransitions,
    bool IsInForceToday,
    string? ActivatedBy,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PriceListEntryDto> Entries);

public sealed record CreatePriceListRequest(string? Code, string? Name, int? CustomerGroupId, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record UpdatePriceListRequest(string? Name, int? CustomerGroupId, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record VolumeBreakRequest(int? MinQuantity, decimal? UnitPrice);

public sealed record SetEntryRequest(decimal? UnitPrice, IReadOnlyList<VolumeBreakRequest>? Breaks);

public sealed record EndPriceListRequest(DateOnly? ValidTo);

public sealed record CopyPriceListRequest(string? Code, string? Name, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record PriceListQuery(
    string? Search = null,
    int? CustomerGroupId = null,
    bool? IsGeneral = null,
    PriceListStatus? Status = null,
    DateOnly? InForceOn = null,
    int? ProductId = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

internal static class PriceListRules
{
    public static ValidationBuilder Period(this ValidationBuilder builder, DateOnly? validFrom, DateOnly? validTo) => builder
        .Required(validFrom, "validFrom")
        .Date(validFrom, "validFrom")
        .Date(validTo, "validTo")
        .DateRange(validFrom, validTo, "validTo", "validFrom");

    public static ValidationBuilder Breaks(this ValidationBuilder builder, IReadOnlyList<VolumeBreakRequest>? breaks)
    {
        if (breaks is null)
        {
            return builder;
        }

        builder.Must(breaks.Count <= VolumeBreaks.MaxBreaks, "breaks", $"Can have at most {VolumeBreaks.MaxBreaks} items.");
        for (var i = 0; i < breaks.Count; i++)
        {
            var item = breaks[i];
            if (item is null)
            {
                builder.AddError($"breaks[{i}]", "Required.");
                continue;
            }

            builder
                .Required(item.MinQuantity, $"breaks[{i}].minQuantity")
                .Range(item.MinQuantity, $"breaks[{i}].minQuantity", 2, VolumeBreaks.MaxQuantity)
                .Price(item.UnitPrice, $"breaks[{i}].unitPrice");
        }

        return builder;
    }
}
