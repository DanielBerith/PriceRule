using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.PriceLists;

/// <summary>
/// Price lists are prepared as drafts, activated for their period and archived when no longer wanted.
/// Activation checks for overlapping lists while holding the write lock, so two overlapping lists for the same
/// customers cannot both become active.
/// </summary>
public sealed class PriceListService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreatePriceListRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", PriceList.CodeMaxLength)
        .Required(request.Name, "name", PriceList.NameMaxLength)
        .Id(request.CustomerGroupId, "customerGroupId", required: false)
        .Period(request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(UpdatePriceListRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", PriceList.NameMaxLength)
        .Id(request.CustomerGroupId, "customerGroupId", required: false)
        .Period(request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(SetEntryRequest request) => new ValidationBuilder()
        .Price(request.UnitPrice, "unitPrice")
        .Breaks(request.Breaks)
        .Build();

    public static ValidationResult Validate(EndPriceListRequest request) => new ValidationBuilder()
        .Required(request.ValidTo, "validTo")
        .Date(request.ValidTo, "validTo")
        .Build();

    public static ValidationResult Validate(CopyPriceListRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", PriceList.CodeMaxLength)
        .Required(request.Name, "name", PriceList.NameMaxLength)
        .Period(request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(PriceListQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.CustomerGroupId, "customerGroupId", required: false)
        .Must(query.CustomerGroupId is null || query.IsGeneral is not true, "isGeneral", "Cannot be true together with customerGroupId.")
        .Defined(query.Status, "status")
        .Date(query.InForceOn, "inForceOn")
        .Id(query.ProductId, "productId", required: false)
        .Paging(query)
        .Build();

    public async Task<PagedResult<PriceListSummaryDto>> ListAsync(PriceListQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var lists = db.PriceLists.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            lists = lists.Where(l =>
                EF.Functions.Like(l.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(l.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.CustomerGroupId is { } groupId)
        {
            lists = lists.Where(l => l.CustomerGroupId == groupId);
        }

        if (query.IsGeneral is { } isGeneral)
        {
            lists = lists.Where(l => (l.CustomerGroupId == null) == isGeneral);
        }

        if (query.Status is { } status)
        {
            lists = lists.Where(l => l.Status == status);
        }

        if (query.InForceOn is { } date)
        {
            lists = lists.Where(l => l.Status == PriceListStatus.Active && l.ValidFrom <= date && (l.ValidTo == null || l.ValidTo >= date));
        }

        if (query.ProductId is { } productId)
        {
            lists = lists.Where(l => l.Entries.Any(e => e.ProductId == productId));
        }

        var page = await lists
            .OrderBy(l => l.CustomerGroupId != null)
            .ThenBy(l => l.CustomerGroupId)
            .ThenByDescending(l => l.ValidFrom)
            .ThenBy(l => l.Code)
            .ToPagedResultAsync(query, cancellationToken);
        var groups = await GroupCodesAsync(page.Items.Select(l => l.CustomerGroupId), cancellationToken);
        var today = timeProvider.Today();
        return new PagedResult<PriceListSummaryDto>(
            page.Items.Select(l => new PriceListSummaryDto(
                l.Id,
                l.Code,
                l.Name,
                l.CustomerGroupId,
                GroupCode(l, groups),
                l.IsGeneral,
                l.ValidFrom,
                l.ValidTo,
                l.Status,
                l.IsInForceOn(today),
                l.Entries.Count,
                l.CreatedAt)).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<PriceListDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var list = await db.PriceLists.AsNoTracking().FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> CreateAsync(CreatePriceListRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        await EnsureGroupAsync(request.CustomerGroupId, cancellationToken);
        var list = new PriceList(
            request.Code!,
            request.Name!,
            request.CustomerGroupId,
            new ValidityPeriod(request.ValidFrom!.Value, request.ValidTo),
            timeProvider.GetUtcNow());
        await EnsureCodeFreeAsync(list.Code, cancellationToken);
        db.PriceLists.Add(list);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> UpdateAsync(int id, UpdatePriceListRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var list = await db.PriceLists.FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        await EnsureGroupAsync(request.CustomerGroupId, cancellationToken);
        list.Update(request.Name!, request.CustomerGroupId, new ValidityPeriod(request.ValidFrom!.Value, request.ValidTo));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> SetEntryAsync(int id, int productId, SetEntryRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var list = await db.PriceLists.FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        _ = await db.Products.AsNoTracking().FindRequiredAsync(productId, Product.EntityName, cancellationToken);
        var breaks = (request.Breaks ?? []).Select(b => new VolumeBreak(b.MinQuantity!.Value, b.UnitPrice!.Value));
        list.SetEntry(productId, request.UnitPrice!.Value, breaks);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> RemoveEntryAsync(int id, int productId, CancellationToken cancellationToken)
    {
        var list = await db.PriceLists.FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        list.RemoveEntry(productId);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var list = await db.RunExclusiveAsync(
            async () =>
            {
                var list = await db.PriceLists.FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
                var active = await db.PriceLists.AsNoTracking()
                    .Where(l => l.Id != id && l.Status == PriceListStatus.Active && l.CustomerGroupId == list.CustomerGroupId)
                    .ToListAsync(cancellationToken);
                list.Activate(active, timeProvider.Today(), currentUser.Name, timeProvider.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                return list;
            },
            cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> EndAsync(int id, EndPriceListRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var list = await db.PriceLists.FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        list.EndOn(request.ValidTo!.Value, timeProvider.Today());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    public async Task<PriceListDto> ArchiveAsync(int id, CancellationToken cancellationToken)
    {
        var list = await db.PriceLists.FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        list.Archive(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(list, cancellationToken);
    }

    /// <summary>Starts a new draft with the same customers and prices, for preparing the next price change.</summary>
    public async Task<PriceListDto> CopyAsync(int id, CopyPriceListRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var source = await db.PriceLists.AsNoTracking().FindRequiredAsync(id, PriceList.EntityName, cancellationToken);
        var copy = source.CopyAs(request.Code!, request.Name!, new ValidityPeriod(request.ValidFrom!.Value, request.ValidTo), timeProvider.GetUtcNow());
        await EnsureCodeFreeAsync(copy.Code, cancellationToken);
        db.PriceLists.Add(copy);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(copy, cancellationToken);
    }

    private async Task EnsureCodeFreeAsync(string code, CancellationToken cancellationToken)
    {
        if (await db.PriceLists.AnyAsync(l => l.Code == code, cancellationToken))
        {
            throw new ConflictException($"Price list code {code} is already in use.");
        }
    }

    private async Task EnsureGroupAsync(int? groupId, CancellationToken cancellationToken)
    {
        if (groupId is { } id && !await db.CustomerGroups.AnyAsync(g => g.Id == id, cancellationToken))
        {
            throw new NotFoundException(CustomerGroup.EntityName, id);
        }
    }

    private async Task<Dictionary<int, string>> GroupCodesAsync(IEnumerable<int?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.OfType<int>().Distinct().ToList();
        return await db.CustomerGroups.AsNoTracking()
            .Where(g => wanted.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.Code, cancellationToken);
    }

    private static string? GroupCode(PriceList list, IReadOnlyDictionary<int, string> groups) =>
        list.CustomerGroupId is { } groupId ? groups[groupId] : null;

    private async Task<PriceListDto> ToDtoAsync(PriceList list, CancellationToken cancellationToken)
    {
        var productIds = list.Entries.Select(e => e.ProductId).ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var groups = await GroupCodesAsync([list.CustomerGroupId], cancellationToken);
        var entries = list.Entries
            .Select(e => new PriceListEntryDto(
                e.ProductId,
                products[e.ProductId].Sku,
                products[e.ProductId].Name,
                e.UnitPrice,
                products[e.ProductId].BasePrice,
                e.Breaks.Select(b => new VolumeBreakDto(b.MinQuantity, b.UnitPrice)).ToList()))
            .OrderBy(e => e.Sku, StringComparer.Ordinal)
            .ToList();
        return new PriceListDto(
            list.Id,
            list.Code,
            list.Name,
            list.CustomerGroupId,
            GroupCode(list, groups),
            list.IsGeneral,
            list.ValidFrom,
            list.ValidTo,
            list.Status,
            list.AllowedTransitions,
            list.IsInForceOn(timeProvider.Today()),
            list.ActivatedBy,
            list.ActivatedAt,
            list.ArchivedAt,
            list.CreatedAt,
            entries);
    }
}
