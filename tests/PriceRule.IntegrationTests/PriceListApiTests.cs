using System.Net;
using PriceRule.Application.PriceLists;
using PriceRule.Domain.PriceLists;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class PriceListApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_new_list_is_a_draft_for_its_group()
    {
        var group = await _api.CreateGroupAsync();

        var response = await _api.PostPriceListAsync(group.Id, Day(0), Day(90), "trade-x1");

        var list = await response.ReadAsync<PriceListDto>(HttpStatusCode.Created);
        Assert.Equal(("TRADE-X1", group.Code, false, PriceListStatus.Draft), (list.Code, list.CustomerGroupCode, list.IsGeneral, list.Status));
        Assert.Equal([PriceListStatus.Active, PriceListStatus.Archived], list.AllowedTransitions);
        Assert.False(list.IsInForceToday);
    }

    [Fact]
    public async Task Prices_and_volume_breaks_are_set_per_product()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync(24m);
        var list = await _api.CreatePriceListAsync(group.Id, Day(0));

        var updated = await _api.SetEntryAsync(list.Id, product.Id, 22m, (50, 18.5m), (10, 20m));

        var entry = Assert.Single(updated.Entries);
        Assert.Equal((product.Sku, 22m, 24m), (entry.Sku, entry.UnitPrice, entry.BasePrice));
        Assert.Equal([new VolumeBreakDto(10, 20m), new VolumeBreakDto(50, 18.5m)], entry.Breaks);
    }

    [Fact]
    public async Task A_break_that_is_not_cheaper_is_a_broken_rule()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var list = await _api.CreatePriceListAsync(group.Id, Day(0));

        var response = await _api.PutEntryAsync(list.Id, product.Id, 9m, (10, 9m));

        var problem = await response.ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("break_price_not_lower", problem.Code());
    }

    [Fact]
    public async Task A_price_for_an_unknown_product_is_not_found()
    {
        var list = await _api.CreatePriceListAsync((await _api.CreateGroupAsync()).Id, Day(0));

        await (await _api.PutEntryAsync(list.Id, 99999, 9m)).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_price_can_be_taken_off_a_draft()
    {
        var group = await _api.CreateGroupAsync();
        var keep = await _api.CreateProductAsync();
        var drop = await _api.CreateProductAsync();
        var list = await _api.CreatePriceListAsync(group.Id, Day(0), null, (keep.Id, 9m), (drop.Id, 8m));

        var updated = await (await _api.Client.DeleteAsync($"/api/price-lists/{list.Id}/entries/{drop.Id}")).ReadAsync<PriceListDto>();

        Assert.Equal([keep.Id], updated.Entries.Select(e => e.ProductId));
    }

    [Fact]
    public async Task Activating_puts_the_list_in_force_and_raises_an_event()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var list = await _api.CreatePriceListAsync(group.Id, Day(0), Day(90), (product.Id, 9m));

        var active = await _api.As("user7").ActivateListAsync(list.Id);

        Assert.Equal((PriceListStatus.Active, true, "user7"), (active.Status, active.IsInForceToday, active.ActivatedBy));
        var activated = Assert.Single(factory.Events.Received<PriceListActivated>(), e => e.PriceListId == list.Id);
        Assert.Equal((group.Id, Day(0), (DateOnly?)Day(90), "user7"), (activated.CustomerGroupId, activated.ValidFrom, activated.ValidTo, activated.ActivatedBy));
    }

    [Fact]
    public async Task An_empty_list_cannot_be_activated()
    {
        var list = await _api.CreatePriceListAsync((await _api.CreateGroupAsync()).Id, Day(0));

        Assert.Equal("price_list_empty", (await (await _api.PostActivateListAsync(list.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_second_overlapping_list_for_the_group_cannot_be_activated()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var current = await _api.GroupListAsync(group.Id, (product.Id, 9m));
        var next = await _api.CreatePriceListAsync(group.Id, Day(30), null, (product.Id, 9.5m));

        var problem = await (await _api.PostActivateListAsync(next.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("price_list_overlap", problem.Code());
        Assert.Contains($"overlaps active price list {current.Code}", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ending_the_current_list_lets_the_next_one_follow_on()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var current = await _api.GroupListAsync(group.Id, (product.Id, 9m));
        var next = await _api.CreatePriceListAsync(group.Id, Day(30), null, (product.Id, 9.5m));

        var ended = await (await _api.Client.PostJsonAsync($"/api/price-lists/{current.Id}/end", new EndPriceListRequest(Day(29)))).ReadAsync<PriceListDto>();
        var activated = await _api.ActivateListAsync(next.Id);

        Assert.Equal(Day(29), ended.ValidTo);
        Assert.Equal(PriceListStatus.Active, activated.Status);
        Assert.False(activated.IsInForceToday);
    }

    [Fact]
    public async Task An_active_list_cannot_be_edited()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var list = await _api.GroupListAsync(group.Id, (product.Id, 9m));

        var problem = await (await _api.PutEntryAsync(list.Id, product.Id, 8m)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("price_list_not_draft", problem.Code());
    }

    [Fact]
    public async Task An_archived_list_cannot_be_activated_again()
    {
        var group = await _api.CreateGroupAsync();
        var list = await _api.GroupListAsync(group.Id, ((await _api.CreateProductAsync()).Id, 9m));

        var archived = await (await _api.Client.PostAsync($"/api/price-lists/{list.Id}/archive", null)).ReadAsync<PriceListDto>();
        var problem = await (await _api.PostActivateListAsync(list.Id)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal(PriceListStatus.Archived, archived.Status);
        Assert.Empty(archived.AllowedTransitions);
        Assert.Equal("invalid_status_transition", problem.Code());
        Assert.Equal("Price list cannot move from Archived to Active.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_copy_starts_a_new_draft_with_the_same_prices()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var list = await _api.GroupListAsync(group.Id, (product.Id, 9m));

        var response = await _api.Client.PostJsonAsync($"/api/price-lists/{list.Id}/copy", new CopyPriceListRequest(UniqueCode("COPY"), "Next", Day(60), null));

        var copy = await response.ReadAsync<PriceListDto>(HttpStatusCode.Created);
        Assert.Equal((PriceListStatus.Draft, group.Id, Day(60)), (copy.Status, copy.CustomerGroupId, copy.ValidFrom));
        Assert.Equal([(product.Id, 9m)], copy.Entries.Select(e => (e.ProductId, e.UnitPrice)));
    }

    [Fact]
    public async Task Lists_are_filtered_by_group_status_date_and_product()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var active = await _api.GroupListAsync(group.Id, (product.Id, 9m));
        var draft = await _api.CreatePriceListAsync(group.Id, Day(100), null, (product.Id, 9.5m));
        await _api.CreatePriceListAsync(group.Id, Day(100));

        var all = await _api.ListAsync<PriceListSummaryDto>($"/api/price-lists?customerGroupId={group.Id}");
        var drafts = await _api.ListAsync<PriceListSummaryDto>($"/api/price-lists?customerGroupId={group.Id}&status=Draft");
        var inForce = await _api.ListAsync<PriceListSummaryDto>($"/api/price-lists?customerGroupId={group.Id}&inForceOn={Day(5):yyyy-MM-dd}");
        var withProduct = await _api.ListAsync<PriceListSummaryDto>($"/api/price-lists?productId={product.Id}");

        Assert.Equal(3, all.TotalCount);
        Assert.Equal(2, drafts.TotalCount);
        Assert.Equal([active.Id], inForce.Items.Select(l => l.Id));
        Assert.Equal([draft.Id, active.Id], withProduct.Items.Select(l => l.Id));
        Assert.Equal(1, withProduct.Items[0].EntryCount);
    }

    [Fact]
    public async Task A_list_for_an_unknown_group_is_not_found() =>
        await (await _api.PostPriceListAsync(99999, Day(0))).ProblemAsync(HttpStatusCode.NotFound);

    [Fact]
    public async Task General_lists_are_kept_apart_from_group_lists()
    {
        await using var own = new ApiFactory();
        var api = own.Api();
        var product = await api.CreateProductAsync();
        var general = await api.ActivateListAsync((await api.CreatePriceListAsync(null, Day(0), null, (product.Id, 9m))).Id);
        var group = await api.GroupListAsync((await api.CreateGroupAsync()).Id, (product.Id, 8m));
        var secondGeneral = await api.CreatePriceListAsync(null, Day(10), Day(20), (product.Id, 8.5m));

        var generalOnly = await api.ListAsync<PriceListSummaryDto>("/api/price-lists?isGeneral=true");
        var overlap = await (await api.PostActivateListAsync(secondGeneral.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.True(general.IsGeneral);
        Assert.False(group.IsGeneral);
        Assert.Equal([general.Id, secondGeneral.Id], generalOnly.Items.Select(l => l.Id).Order());
        Assert.Equal("price_list_overlap", overlap.Code());
    }
}
