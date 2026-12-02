using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Catalogue;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Catalogue;

public sealed record CategoryDto(int Id, string Code, string Name, int ProductCount, DateTimeOffset CreatedAt);

public sealed record CreateCategoryRequest(string? Code, string? Name);

public sealed record RenameCategoryRequest(string? Name);

public sealed record CategoryQuery(string? Search = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class CategoryService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateCategoryRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Category.CodeMaxLength)
        .Required(request.Name, "name", Category.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameCategoryRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Category.NameMaxLength)
        .Build();

    public static ValidationResult Validate(CategoryQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<CategoryDto>> ListAsync(CategoryQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var categories = db.Categories.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            categories = categories.Where(c =>
                EF.Functions.Like(c.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(c.Name, pattern, SearchPattern.EscapeCharacter));
        }

        var page = await categories.OrderBy(c => c.Code).ToPagedResultAsync(query, cancellationToken);
        var ids = page.Items.Select(c => c.Id).ToList();
        var counts = await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.CategoryId))
            .GroupBy(p => p.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return new PagedResult<CategoryDto>(
            page.Items.Select(c => ToDto(c, counts.GetValueOrDefault(c.Id))).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<CategoryDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var category = await db.Categories.AsNoTracking().FindRequiredAsync(id, Category.EntityName, cancellationToken);
        return ToDto(category, await db.Products.CountAsync(p => p.CategoryId == id, cancellationToken));
    }

    public async Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var category = new Category(request.Code!, request.Name!, timeProvider.GetUtcNow());
        if (await db.Categories.AnyAsync(c => c.Code == category.Code, cancellationToken))
        {
            throw new ConflictException($"Category code {category.Code} is already in use.");
        }

        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(category, 0);
    }

    public async Task<CategoryDto> RenameAsync(int id, RenameCategoryRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var category = await db.Categories.FindRequiredAsync(id, Category.EntityName, cancellationToken);
        category.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(category, await db.Products.CountAsync(p => p.CategoryId == id, cancellationToken));
    }

    private static CategoryDto ToDto(Category category, int productCount) =>
        new(category.Id, category.Code, category.Name, productCount, category.CreatedAt);
}
