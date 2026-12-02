using System.Net;
using PriceRule.Application.Catalogue;
using PriceRule.Application.Common;
using PriceRule.Application.Customers;
using PriceRule.Application.PriceLists;
using PriceRule.Application.Promotions;
using PriceRule.Application.Quotes;
using PriceRule.Domain.Promotions;

namespace PriceRule.IntegrationTests.Infrastructure;

/// <summary>
/// Shortcuts for setting up the catalogue, customers, price lists and promotions through the HTTP API. Each
/// helper creates records with codes of their own, so tests sharing a database do not see each other's prices.
/// </summary>
public sealed class TestApi(ApiFactory factory, string actor)
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(ApiFactory.StartTime.UtcDateTime);

    public HttpClient Client { get; } = factory.ClientFor(actor);

    public TestApi As(string otherActor) => new(factory, otherActor);

    public static DateOnly Day(int offset) => Today.AddDays(offset);

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public async Task<CategoryDto> CreateCategoryAsync() =>
        await (await Client.PostJsonAsync("/api/categories", new CreateCategoryRequest(UniqueCode("CAT"), "Category"))).ReadAsync<CategoryDto>(HttpStatusCode.Created);

    public async Task<ProductDto> CreateProductAsync(decimal basePrice = 10m, int? categoryId = null) =>
        await (await Client.PostJsonAsync(
            "/api/products",
            new CreateProductRequest(UniqueCode("SKU"), "Product", categoryId ?? (await CreateCategoryAsync()).Id, basePrice))).ReadAsync<ProductDto>(HttpStatusCode.Created);

    public async Task<CustomerGroupDto> CreateGroupAsync() =>
        await (await Client.PostJsonAsync("/api/customer-groups", new CreateCustomerGroupRequest(UniqueCode("GRP"), "Group"))).ReadAsync<CustomerGroupDto>(HttpStatusCode.Created);

    public async Task<CustomerDto> CreateCustomerAsync(int? groupId = null) =>
        await (await Client.PostJsonAsync("/api/customers", new CreateCustomerRequest(UniqueCode("C"), "Customer 001", groupId))).ReadAsync<CustomerDto>(HttpStatusCode.Created);

    /// <summary>A customer in a group of their own.</summary>
    public async Task<CustomerDto> CreateGroupCustomerAsync() => await CreateCustomerAsync((await CreateGroupAsync()).Id);

    public Task<HttpResponseMessage> PostPriceListAsync(int? groupId, DateOnly from, DateOnly? to = null, string? code = null) =>
        Client.PostJsonAsync("/api/price-lists", new CreatePriceListRequest(code ?? UniqueCode("PL"), "Price list", groupId, from, to));

    /// <summary>A draft price list holding the given prices.</summary>
    public async Task<PriceListDto> CreatePriceListAsync(int? groupId, DateOnly from, DateOnly? to = null, params (int ProductId, decimal Price)[] prices)
    {
        var list = await (await PostPriceListAsync(groupId, from, to)).ReadAsync<PriceListDto>(HttpStatusCode.Created);
        foreach (var (productId, price) in prices)
        {
            list = await SetEntryAsync(list.Id, productId, price);
        }

        return list;
    }

    public Task<HttpResponseMessage> PutEntryAsync(int listId, int productId, decimal price, params (int MinQuantity, decimal Price)[] breaks) =>
        Client.PutJsonAsync(
            $"/api/price-lists/{listId}/entries/{productId}",
            new SetEntryRequest(price, breaks.Select(b => new VolumeBreakRequest(b.MinQuantity, b.Price)).ToList()));

    public async Task<PriceListDto> SetEntryAsync(int listId, int productId, decimal price, params (int MinQuantity, decimal Price)[] breaks) =>
        await (await PutEntryAsync(listId, productId, price, breaks)).ReadAsync<PriceListDto>();

    public Task<HttpResponseMessage> PostActivateListAsync(int listId) => Client.PostAsync($"/api/price-lists/{listId}/activate", null);

    public async Task<PriceListDto> ActivateListAsync(int listId) => await (await PostActivateListAsync(listId)).ReadAsync<PriceListDto>();

    /// <summary>An active price list for a group, from today with no end, holding the given prices.</summary>
    public async Task<PriceListDto> GroupListAsync(int groupId, params (int ProductId, decimal Price)[] prices) =>
        await ActivateListAsync((await CreatePriceListAsync(groupId, Today, null, prices)).Id);

    public static CreatePromotionRequest Promotion(
        decimal value = 10m,
        DiscountType type = DiscountType.Percentage,
        int? categoryId = null,
        IReadOnlyList<int>? productIds = null,
        int starts = 0,
        int ends = 30,
        bool exclusive = false,
        int? groupId = null,
        int? minQuantity = null) =>
        new(
            UniqueCode("PROMO"),
            "Promotion",
            type,
            value,
            Day(starts),
            Day(ends),
            categoryId is not null ? PromotionTarget.Category : productIds is not null ? PromotionTarget.Products : PromotionTarget.AllProducts,
            exclusive,
            categoryId,
            productIds,
            groupId,
            minQuantity);

    public Task<HttpResponseMessage> PostPromotionAsync(CreatePromotionRequest request) => Client.PostJsonAsync("/api/promotions", request);

    public async Task<PromotionDto> CreatePromotionAsync(CreatePromotionRequest request) =>
        await (await PostPromotionAsync(request)).ReadAsync<PromotionDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostActivatePromotionAsync(int id) => Client.PostAsync($"/api/promotions/{id}/activate", null);

    /// <summary>Creates and publishes a promotion.</summary>
    public async Task<PromotionDto> PublishAsync(CreatePromotionRequest request) =>
        await (await PostActivatePromotionAsync((await CreatePromotionAsync(request)).Id)).ReadAsync<PromotionDto>();

    public Task<HttpResponseMessage> PostQuoteAsync(int? customerId, DateOnly? date, params (int ProductId, int Quantity)[] lines) =>
        Client.PostJsonAsync("/api/quotes", new QuoteRequest(customerId, date, lines.Select(l => new QuoteLineRequest(l.ProductId, null, l.Quantity)).ToList()));

    public async Task<QuoteDto> QuoteAsync(int? customerId, params (int ProductId, int Quantity)[] lines) =>
        await (await PostQuoteAsync(customerId, null, lines)).ReadAsync<QuoteDto>();

    public Task<PagedResult<T>> ListAsync<T>(string url) => Client.GetOkAsync<PagedResult<T>>(url);
}
