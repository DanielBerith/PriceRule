using PriceRule.Application.Audit;
using PriceRule.Application.Common;
using PriceRule.Application.Customers;
using PriceRule.Application.PriceLists;
using PriceRule.Application.Promotions;
using PriceRule.Domain.Auditing;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class AuditApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private Task<PagedResult<AuditEntryDto>> HistoryAsync(string entityType, int id) =>
        _api.ListAsync<AuditEntryDto>($"/api/audit?entityType={entityType}&entityId={id}");

    [Fact]
    public async Task A_price_list_is_audited_from_creation_to_its_new_end_date()
    {
        var group = await _api.CreateGroupAsync();
        var list = await _api.CreatePriceListAsync(group.Id, Today, null, ((await _api.CreateProductAsync()).Id, 9m));
        await _api.As("user2").ActivateListAsync(list.Id);
        await _api.As("user3").Client.PostJsonAsync($"/api/price-lists/{list.Id}/end", new EndPriceListRequest(Day(10)));

        var history = (await HistoryAsync("PriceList", list.Id)).Items;

        Assert.Equal(["Changed ValidTo", "Status changed from Draft to Active", "PriceList created"], history.Select(e => e.Summary));
        Assert.Equal(["user3", "user2", "user1"], history.Select(e => e.Actor));
        Assert.Equal("2026-03-26", history[0].Changes.GetProperty("ValidTo").GetProperty("to").GetString());
        Assert.Equal("user2", history[1].Changes.GetProperty("ActivatedBy").GetProperty("to").GetString());
    }

    [Fact]
    public async Task Price_list_entries_are_audited_with_their_breaks()
    {
        var list = await _api.CreatePriceListAsync((await _api.CreateGroupAsync()).Id, Today);
        var product = await _api.CreateProductAsync();
        await _api.SetEntryAsync(list.Id, product.Id, 9m);
        await _api.SetEntryAsync(list.Id, product.Id, 8.5m, (10, 8m));

        // Tests in a class run one at a time, so the two latest entry changes are this test's.
        var entries = (await _api.ListAsync<AuditEntryDto>("/api/audit?entityType=PriceListEntry&pageSize=2")).Items;

        var updated = entries[0];
        Assert.Equal(AuditAction.Updated, updated.Action);
        Assert.Equal(updated.EntityId, entries[1].EntityId);
        Assert.Equal(9m, updated.Changes.GetProperty("UnitPrice").GetProperty("from").GetDecimal());
        Assert.Equal(8.5m, updated.Changes.GetProperty("UnitPrice").GetProperty("to").GetDecimal());
        Assert.Equal(10, updated.Changes.GetProperty("Breaks").GetProperty("to")[0].GetProperty("minQuantity").GetInt32());
        Assert.Equal(list.Id, entries[1].Changes.GetProperty("PriceListId").GetInt32());
        Assert.Equal("PriceListEntry created", entries[1].Summary);
    }

    [Fact]
    public async Task Cancelling_a_promotion_records_the_actor_and_reason()
    {
        var promotion = await _api.PublishAsync(Promotion(categoryId: (await _api.CreateCategoryAsync()).Id));
        await _api.As("user9").Client.PostJsonAsync($"/api/promotions/{promotion.Id}/cancel", new CancelPromotionRequest("Supplier price rise"));

        var latest = (await HistoryAsync("Promotion", promotion.Id)).Items[0];

        Assert.Equal(("Status changed from Running to Cancelled", "user9"), (latest.Summary, latest.Actor));
        Assert.Equal("Supplier price rise", latest.Changes.GetProperty("CancellationReason").GetProperty("to").GetString());
    }

    [Fact]
    public async Task A_withdrawn_customer_price_keeps_its_values_in_the_audit()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();
        var price = await (await _api.Client.PostJsonAsync("/api/customer-prices", new CreateCustomerPriceRequest(customer.Id, product.Id, 9.25m, Today, null))).ReadAsync<CustomerPriceDto>(System.Net.HttpStatusCode.Created);
        await _api.As("user5").Client.DeleteAsync($"/api/customer-prices/{price.Id}");

        var deleted = (await HistoryAsync("CustomerPrice", price.Id)).Items[0];

        Assert.Equal(("CustomerPrice deleted", "user5"), (deleted.Summary, deleted.Actor));
        Assert.Equal(9.25m, deleted.Changes.GetProperty("UnitPrice").GetDecimal());
    }

    [Fact]
    public async Task Deactivation_is_summarised()
    {
        var product = await _api.CreateProductAsync();
        await _api.Client.PostAsync($"/api/products/{product.Id}/deactivate", null);

        Assert.Equal("Product deactivated", (await HistoryAsync("Product", product.Id)).Items[0].Summary);
    }

    [Fact]
    public async Task Entries_are_filtered_by_actor_and_action()
    {
        var actor = UniqueCode("auditor");
        await _api.As(actor).CreateCategoryAsync();
        await _api.As(actor).CreateGroupAsync();

        var byActor = await _api.ListAsync<AuditEntryDto>($"/api/audit?actor={actor}");
        var created = await _api.ListAsync<AuditEntryDto>($"/api/audit?actor={actor}&action=Created&entityType=Category");

        Assert.Equal(2, byActor.TotalCount);
        Assert.Equal("Category", Assert.Single(created.Items).EntityType);
    }
}
