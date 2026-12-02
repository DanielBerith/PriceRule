using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using PriceRule.Domain.Promotions;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Promotions;

public sealed class PromotionService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreatePromotionRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Promotion.CodeMaxLength)
        .Terms(request.WithoutCode())
        .Build();

    public static ValidationResult Validate(UpdatePromotionRequest request) => new ValidationBuilder()
        .Terms(request)
        .Build();

    public static ValidationResult Validate(CancelPromotionRequest request) => new ValidationBuilder()
        .Optional(request.Reason, "reason", Promotion.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(PromotionQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Defined(query.Status, "status")
        .Defined(query.DiscountType, "discountType")
        .Defined(query.Target, "target")
        .Id(query.CustomerGroupId, "customerGroupId", required: false)
        .Id(query.CategoryId, "categoryId", required: false)
        .Date(query.RunsOn, "runsOn")
        .Paging(query)
        .Build();

    public async Task<PagedResult<PromotionDto>> ListAsync(PromotionQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var promotions = db.Promotions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            promotions = promotions.Where(p =>
                EF.Functions.Like(p.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(p.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.Status is { } status)
        {
            promotions = promotions.Where(p => p.Status == status);
        }

        if (query.DiscountType is { } discountType)
        {
            promotions = promotions.Where(p => p.DiscountType == discountType);
        }

        if (query.Target is { } target)
        {
            promotions = promotions.Where(p => p.Target == target);
        }

        if (query.IsExclusive is { } isExclusive)
        {
            promotions = promotions.Where(p => p.IsExclusive == isExclusive);
        }

        if (query.CustomerGroupId is { } groupId)
        {
            promotions = promotions.Where(p => p.CustomerGroupId == groupId);
        }

        if (query.CategoryId is { } categoryId)
        {
            promotions = promotions.Where(p => p.CategoryId == categoryId);
        }

        if (query.RunsOn is { } date)
        {
            promotions = promotions.AppliesOn(date);
        }

        var today = timeProvider.Today();
        return await promotions
            .OrderByDescending(p => p.StartsOn)
            .ThenBy(p => p.Code)
            .ToPagedResultAsync(query, p => PromotionDto.From(p, today), cancellationToken);
    }

    public async Task<PromotionDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var promotion = await db.Promotions.AsNoTracking().FindRequiredAsync(id, Promotion.EntityName, cancellationToken);
        return PromotionDto.From(promotion, timeProvider.Today());
    }

    public async Task<PromotionDto> CreateAsync(CreatePromotionRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var terms = request.WithoutCode();
        await EnsureReferencesAsync(terms, cancellationToken);
        var promotion = new Promotion(request.Code!, terms.ToTerms(), timeProvider.GetUtcNow());
        if (await db.Promotions.AnyAsync(p => p.Code == promotion.Code, cancellationToken))
        {
            throw new ConflictException($"Promotion code {promotion.Code} is already in use.");
        }

        db.Promotions.Add(promotion);
        await db.SaveChangesAsync(cancellationToken);
        return PromotionDto.From(promotion, timeProvider.Today());
    }

    public async Task<PromotionDto> UpdateAsync(int id, UpdatePromotionRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var promotion = await db.Promotions.FindRequiredAsync(id, Promotion.EntityName, cancellationToken);
        await EnsureReferencesAsync(request, cancellationToken);
        promotion.Update(request.ToTerms());
        await db.SaveChangesAsync(cancellationToken);
        return PromotionDto.From(promotion, timeProvider.Today());
    }

    /// <summary>Publishes a draft: it starts running now if its first day has come, otherwise on that day.</summary>
    public Task<PromotionDto> ActivateAsync(int id, CancellationToken cancellationToken) =>
        ChangeAsync(id, (p, today, now) => p.Activate(today, currentUser.Name, now), cancellationToken);

    public Task<PromotionDto> CancelAsync(int id, CancelPromotionRequest? request, CancellationToken cancellationToken)
    {
        var body = request ?? new CancelPromotionRequest(null);
        Validate(body).ThrowIfInvalid();
        return ChangeAsync(id, (p, _, now) => p.Cancel(currentUser.Name, body.Reason, now), cancellationToken);
    }

    /// <summary>
    /// Starts the scheduled promotions whose first day has come and ends the running ones whose last day has
    /// passed. Run by the daily job, and safe to run again: a second run the same day finds nothing to do.
    /// </summary>
    public Task<ScheduleRunDto> RunScheduleAsync(CancellationToken cancellationToken) =>
        ConcurrencyRetry.RunAsync(db, async () =>
        {
            var today = timeProvider.Today();
            var due = await db.Promotions
                .Where(p => (p.Status == PromotionStatus.Scheduled && p.StartsOn <= today)
                    || (p.Status == PromotionStatus.Running && p.EndsOn < today))
                .ToListAsync(cancellationToken);
            var changes = PromotionScheduler.Run(due, today, timeProvider.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return new ScheduleRunDto(
                today,
                changes.Started.Select(p => p.Code).ToList(),
                changes.Ended.Select(p => p.Code).ToList());
        });

    private async Task<PromotionDto> ChangeAsync(int id, Action<Promotion, DateOnly, DateTimeOffset> change, CancellationToken cancellationToken)
    {
        var promotion = await db.Promotions.FindRequiredAsync(id, Promotion.EntityName, cancellationToken);
        var today = timeProvider.Today();
        change(promotion, today, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return PromotionDto.From(promotion, today);
    }

    private async Task EnsureReferencesAsync(UpdatePromotionRequest request, CancellationToken cancellationToken)
    {
        if (request.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken))
        {
            throw new NotFoundException(Category.EntityName, categoryId);
        }

        if (request.CustomerGroupId is { } groupId && !await db.CustomerGroups.AnyAsync(g => g.Id == groupId, cancellationToken))
        {
            throw new NotFoundException(CustomerGroup.EntityName, groupId);
        }

        if (request.ProductIds is { Count: > 0 } productIds)
        {
            var found = await db.Products.Where(p => productIds.Contains(p.Id)).Select(p => p.Id).ToListAsync(cancellationToken);
            if (productIds.FirstOrDefault(id => !found.Contains(id)) is var missing and > 0)
            {
                throw new NotFoundException(Product.EntityName, missing);
            }
        }
    }
}

public static class PromotionQueries
{
    /// <summary>Promotions that give their discount on a date: published, not cancelled, and the date within their range.</summary>
    public static IQueryable<Promotion> AppliesOn(this IQueryable<Promotion> promotions, DateOnly date) =>
        promotions.Where(p =>
            (p.Status == PromotionStatus.Scheduled || p.Status == PromotionStatus.Running || p.Status == PromotionStatus.Ended)
            && p.StartsOn <= date
            && p.EndsOn >= date);
}
