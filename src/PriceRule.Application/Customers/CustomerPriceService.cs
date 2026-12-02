using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Customers;

public sealed record CustomerPriceDto(
    int Id,
    int CustomerId,
    string CustomerNumber,
    int ProductId,
    string Sku,
    decimal UnitPrice,
    decimal BasePrice,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool IsValidToday,
    DateTimeOffset CreatedAt);

public sealed record CreateCustomerPriceRequest(int? CustomerId, int? ProductId, decimal? UnitPrice, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record UpdateCustomerPriceRequest(decimal? UnitPrice, DateOnly? ValidFrom, DateOnly? ValidTo);

public sealed record CustomerPriceQuery(
    int? CustomerId = null,
    int? ProductId = null,
    DateOnly? ValidOn = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>Prices agreed with single customers. Two prices for the same customer and product never overlap.</summary>
public sealed class CustomerPriceService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateCustomerPriceRequest request) => new ValidationBuilder()
        .Id(request.CustomerId, "customerId")
        .Id(request.ProductId, "productId")
        .Terms(request.UnitPrice, request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(UpdateCustomerPriceRequest request) => new ValidationBuilder()
        .Terms(request.UnitPrice, request.ValidFrom, request.ValidTo)
        .Build();

    public static ValidationResult Validate(CustomerPriceQuery query) => new ValidationBuilder()
        .Id(query.CustomerId, "customerId", required: false)
        .Id(query.ProductId, "productId", required: false)
        .Date(query.ValidOn, "validOn")
        .Paging(query)
        .Build();

    public async Task<PagedResult<CustomerPriceDto>> ListAsync(CustomerPriceQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var prices = db.CustomerPrices.AsNoTracking();
        if (query.CustomerId is { } customerId)
        {
            prices = prices.Where(p => p.CustomerId == customerId);
        }

        if (query.ProductId is { } productId)
        {
            prices = prices.Where(p => p.ProductId == productId);
        }

        if (query.ValidOn is { } date)
        {
            prices = prices.Where(p => p.ValidFrom <= date && (p.ValidTo == null || p.ValidTo >= date));
        }

        var page = await prices
            .OrderBy(p => p.CustomerId)
            .ThenBy(p => p.ProductId)
            .ThenBy(p => p.ValidFrom)
            .ToPagedResultAsync(query, cancellationToken);
        var lookups = await LookupsAsync(page.Items, cancellationToken);
        return new PagedResult<CustomerPriceDto>(page.Items.Select(p => ToDto(p, lookups)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<CustomerPriceDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var price = await db.CustomerPrices.AsNoTracking().FindRequiredAsync(id, CustomerPrice.EntityName, cancellationToken);
        return ToDto(price, await LookupsAsync([price], cancellationToken));
    }

    public async Task<CustomerPriceDto> CreateAsync(CreateCustomerPriceRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var price = await db.RunExclusiveAsync(
            async () =>
            {
                var customerId = request.CustomerId!.Value;
                var productId = request.ProductId!.Value;
                _ = await db.Customers.AsNoTracking().FindRequiredAsync(customerId, Customer.EntityName, cancellationToken);
                _ = await db.Products.AsNoTracking().FindRequiredAsync(productId, Product.EntityName, cancellationToken);
                var existing = await ExistingAsync(customerId, productId, cancellationToken);
                var created = new CustomerPrice(
                    customerId,
                    productId,
                    request.UnitPrice!.Value,
                    new ValidityPeriod(request.ValidFrom!.Value, request.ValidTo),
                    existing,
                    timeProvider.GetUtcNow());
                db.CustomerPrices.Add(created);
                await db.SaveChangesAsync(cancellationToken);
                return created;
            },
            cancellationToken);
        return ToDto(price, await LookupsAsync([price], cancellationToken));
    }

    public async Task<CustomerPriceDto> UpdateAsync(int id, UpdateCustomerPriceRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var price = await db.RunExclusiveAsync(
            async () =>
            {
                var price = await db.CustomerPrices.FindRequiredAsync(id, CustomerPrice.EntityName, cancellationToken);
                var existing = await ExistingAsync(price.CustomerId, price.ProductId, cancellationToken);
                price.Change(request.UnitPrice!.Value, new ValidityPeriod(request.ValidFrom!.Value, request.ValidTo), existing);
                await db.SaveChangesAsync(cancellationToken);
                return price;
            },
            cancellationToken);
        return ToDto(price, await LookupsAsync([price], cancellationToken));
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var price = await db.CustomerPrices.FindRequiredAsync(id, CustomerPrice.EntityName, cancellationToken);
        db.CustomerPrices.Remove(price);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<CustomerPrice>> ExistingAsync(int customerId, int productId, CancellationToken cancellationToken) =>
        await db.CustomerPrices.AsNoTracking()
            .Where(p => p.CustomerId == customerId && p.ProductId == productId)
            .ToListAsync(cancellationToken);

    private async Task<Lookups> LookupsAsync(IReadOnlyList<CustomerPrice> prices, CancellationToken cancellationToken)
    {
        var customerIds = prices.Select(p => p.CustomerId).Distinct().ToList();
        var productIds = prices.Select(p => p.ProductId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Number, cancellationToken);
        var products = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        return new Lookups(customers, products);
    }

    private CustomerPriceDto ToDto(CustomerPrice price, Lookups lookups)
    {
        var product = lookups.Products[price.ProductId];
        return new CustomerPriceDto(
            price.Id,
            price.CustomerId,
            lookups.Customers[price.CustomerId],
            price.ProductId,
            product.Sku,
            price.UnitPrice,
            product.BasePrice,
            price.ValidFrom,
            price.ValidTo,
            price.IsValidOn(timeProvider.Today()),
            price.CreatedAt);
    }

    private sealed record Lookups(IReadOnlyDictionary<int, string> Customers, IReadOnlyDictionary<int, Product> Products);
}

internal static class CustomerPriceRules
{
    public static ValidationBuilder Terms(this ValidationBuilder builder, decimal? unitPrice, DateOnly? validFrom, DateOnly? validTo) => builder
        .Price(unitPrice, "unitPrice")
        .Required(validFrom, "validFrom")
        .Date(validFrom, "validFrom")
        .Date(validTo, "validTo")
        .DateRange(validFrom, validTo, "validTo", "validFrom");
}
