using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Application.Promotions;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Pricing;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Quotes;

/// <summary>
/// Prices baskets. A quote is a calculation only: it changes nothing, so it is not audited and can be asked
/// for any date to see the prices that applied or will apply then.
/// </summary>
public sealed class QuoteService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(QuoteRequest request) => new ValidationBuilder()
        .Id(request.CustomerId, "customerId", required: false)
        .Date(request.Date, "date")
        .Lines(request.Lines)
        .Build();

    public static ValidationResult Validate(ProductPriceQuery query) => new ValidationBuilder()
        .Id(query.CustomerId, "customerId", required: false)
        .Range(query.Quantity, "quantity", 1, QuoteCalculator.MaxQuantity)
        .Date(query.Date, "date")
        .Build();

    public async Task<QuoteDto> QuoteAsync(QuoteRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var lines = await ResolveLinesAsync(request.Lines!, cancellationToken);
        var context = await ContextAsync(request.CustomerId, request.Date ?? timeProvider.Today(), lines.Select(l => l.Product.Id).ToList(), cancellationToken);
        var basket = QuoteCalculator.Quote(context, lines);
        return new QuoteDto(
            basket.Date,
            context.Customer?.Id,
            context.Customer?.Number,
            context.Group?.Id,
            context.Group?.Code,
            basket.Lines.Count,
            basket.Quantity,
            basket.GrossTotal,
            basket.DiscountTotal,
            basket.NetTotal,
            basket.Lines.SelectMany(l => l.AppliedRules).Select(r => r.Reference).Distinct().ToList(),
            basket.Lines.Select(QuoteLineDto.From).ToList());
    }

    /// <summary>The price of one product for a quantity, with the same rules and explanation as a quote line.</summary>
    public async Task<QuoteLineDto> PriceProductAsync(int productId, ProductPriceQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var product = await db.Products.AsNoTracking().FindRequiredAsync(productId, Product.EntityName, cancellationToken);
        var context = await ContextAsync(query.CustomerId, query.Date ?? timeProvider.Today(), [productId], cancellationToken);
        context.Customer?.EnsureActive();
        return QuoteLineDto.From(QuoteCalculator.PriceLine(context, new BasketLine(product, query.Quantity ?? 1), 1));
    }

    private async Task<List<BasketLine>> ResolveLinesAsync(IReadOnlyList<QuoteLineRequest> lines, CancellationToken cancellationToken)
    {
        var ids = lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).Distinct().ToList();
        var skus = lines.Where(l => l.Sku is not null).Select(l => l.Sku!.Trim().ToUpperInvariant()).Distinct().ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id) || skus.Contains(p.Sku))
            .ToListAsync(cancellationToken);

        var errors = new ValidationBuilder();
        var resolved = new List<BasketLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var product = line.ProductId is { } id
                ? products.FirstOrDefault(p => p.Id == id)
                : products.FirstOrDefault(p => p.Sku == line.Sku!.Trim().ToUpperInvariant());
            if (product is null)
            {
                errors.AddError(
                    line.ProductId is null ? $"lines[{i}].sku" : $"lines[{i}].productId",
                    line.ProductId is { } missing ? $"There is no product {missing}." : $"There is no product with SKU {line.Sku!.Trim()}.");
                continue;
            }

            resolved.Add(new BasketLine(product, line.Quantity!.Value));
        }

        errors.Build().ThrowIfInvalid();
        return resolved;
    }

    private async Task<PricingContext> ContextAsync(int? customerId, DateOnly date, IReadOnlyList<int> productIds, CancellationToken cancellationToken)
    {
        Customer? customer = null;
        CustomerGroup? group = null;
        List<CustomerPrice> customerPrices = [];
        PriceList? groupList = null;
        if (customerId is { } id)
        {
            customer = await db.Customers.AsNoTracking().FindRequiredAsync(id, Customer.EntityName, cancellationToken);
            customerPrices = await db.CustomerPrices.AsNoTracking()
                .Where(p => p.CustomerId == id && productIds.Contains(p.ProductId))
                .Where(p => p.ValidFrom <= date && (p.ValidTo == null || p.ValidTo >= date))
                .ToListAsync(cancellationToken);
            if (customer.CustomerGroupId is { } groupId)
            {
                group = await db.CustomerGroups.AsNoTracking().FirstAsync(g => g.Id == groupId, cancellationToken);
                groupList = await InForce(date).FirstOrDefaultAsync(l => l.CustomerGroupId == groupId, cancellationToken);
            }
        }

        var generalList = await InForce(date).FirstOrDefaultAsync(l => l.CustomerGroupId == null, cancellationToken);
        var promotions = await db.Promotions.AsNoTracking().AppliesOn(date).ToListAsync(cancellationToken);
        var groupIds = promotions.Select(p => p.CustomerGroupId).OfType<int>().Distinct().ToList();
        var groupCodes = await db.CustomerGroups.AsNoTracking()
            .Where(g => groupIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.Code, cancellationToken);
        var categoryIds = promotions.Select(p => p.CategoryId).OfType<int>().Distinct().ToList();
        var categoryCodes = await db.Categories.AsNoTracking()
            .Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Code, cancellationToken);
        return new PricingContext(date, customer, group, customerPrices, groupList, generalList, promotions, groupCodes, categoryCodes);
    }

    private IQueryable<PriceList> InForce(DateOnly date) =>
        db.PriceLists.AsNoTracking()
            .Where(l => l.Status == PriceListStatus.Active && l.ValidFrom <= date && (l.ValidTo == null || l.ValidTo >= date))
            .OrderBy(l => l.Id);
}
