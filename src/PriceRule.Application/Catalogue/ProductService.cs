using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Catalogue;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Catalogue;

public sealed record ProductDto(
    int Id,
    string Sku,
    string Name,
    int CategoryId,
    string CategoryCode,
    decimal BasePrice,
    bool IsActive,
    DateTimeOffset CreatedAt);

public sealed record CreateProductRequest(string? Sku, string? Name, int? CategoryId, decimal? BasePrice);

public sealed record UpdateProductRequest(string? Name, int? CategoryId, decimal? BasePrice);

public sealed record ProductQuery(
    string? Search = null,
    int? CategoryId = null,
    bool? IsActive = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed class ProductService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateProductRequest request) => new ValidationBuilder()
        .Code(request.Sku, "sku", Product.SkuMaxLength)
        .Details(request.Name, request.CategoryId, request.BasePrice)
        .Build();

    public static ValidationResult Validate(UpdateProductRequest request) => new ValidationBuilder()
        .Details(request.Name, request.CategoryId, request.BasePrice)
        .Build();

    public static ValidationResult Validate(ProductQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.CategoryId, "categoryId", required: false)
        .Paging(query)
        .Build();

    public async Task<PagedResult<ProductDto>> ListAsync(ProductQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var products = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            products = products.Where(p =>
                EF.Functions.Like(p.Sku, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(p.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.CategoryId is { } categoryId)
        {
            products = products.Where(p => p.CategoryId == categoryId);
        }

        if (query.IsActive is { } isActive)
        {
            products = products.Where(p => p.IsActive == isActive);
        }

        var page = await products.OrderBy(p => p.Sku).ToPagedResultAsync(query, cancellationToken);
        var categories = await CategoryCodesAsync(page.Items.Select(p => p.CategoryId), cancellationToken);
        return new PagedResult<ProductDto>(
            page.Items.Select(p => ToDto(p, categories[p.CategoryId])).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking().FindRequiredAsync(id, Product.EntityName, cancellationToken);
        return await ToDtoAsync(product, cancellationToken);
    }

    public async Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        await EnsureCategoryAsync(request.CategoryId!.Value, cancellationToken);
        var product = new Product(request.Sku!, Details(request.Name, request.CategoryId, request.BasePrice), timeProvider.GetUtcNow());
        if (await db.Products.AnyAsync(p => p.Sku == product.Sku, cancellationToken))
        {
            throw new ConflictException($"SKU {product.Sku} is already in use.");
        }

        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(product, cancellationToken);
    }

    public async Task<ProductDto> UpdateAsync(int id, UpdateProductRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var product = await db.Products.FindRequiredAsync(id, Product.EntityName, cancellationToken);
        await EnsureCategoryAsync(request.CategoryId!.Value, cancellationToken);
        product.Update(Details(request.Name, request.CategoryId, request.BasePrice));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(product, cancellationToken);
    }

    public Task<ProductDto> DeactivateAsync(int id, CancellationToken cancellationToken) =>
        ChangeAsync(id, p => p.Deactivate(), cancellationToken);

    public Task<ProductDto> ActivateAsync(int id, CancellationToken cancellationToken) =>
        ChangeAsync(id, p => p.Activate(), cancellationToken);

    private async Task<ProductDto> ChangeAsync(int id, Action<Product> change, CancellationToken cancellationToken)
    {
        var product = await db.Products.FindRequiredAsync(id, Product.EntityName, cancellationToken);
        change(product);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(product, cancellationToken);
    }

    private async Task EnsureCategoryAsync(int categoryId, CancellationToken cancellationToken)
    {
        if (!await db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken))
        {
            throw new Domain.Common.NotFoundException(Category.EntityName, categoryId);
        }
    }

    private async Task<Dictionary<int, string>> CategoryCodesAsync(IEnumerable<int> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        return await db.Categories.AsNoTracking()
            .Where(c => wanted.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Code, cancellationToken);
    }

    private async Task<ProductDto> ToDtoAsync(Product product, CancellationToken cancellationToken) =>
        ToDto(product, (await CategoryCodesAsync([product.CategoryId], cancellationToken))[product.CategoryId]);

    private static ProductDto ToDto(Product product, string categoryCode) => new(
        product.Id,
        product.Sku,
        product.Name,
        product.CategoryId,
        categoryCode,
        product.BasePrice,
        product.IsActive,
        product.CreatedAt);

    private static ProductDetails Details(string? name, int? categoryId, decimal? basePrice) =>
        new(name!, categoryId!.Value, basePrice!.Value);
}

internal static class ProductRules
{
    public static ValidationBuilder Details(this ValidationBuilder builder, string? name, int? categoryId, decimal? basePrice) => builder
        .Required(name, "name", Product.NameMaxLength)
        .Id(categoryId, "categoryId")
        .Price(basePrice, "basePrice");
}
