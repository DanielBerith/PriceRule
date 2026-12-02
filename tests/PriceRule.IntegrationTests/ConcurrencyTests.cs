using System.Net;
using PriceRule.Application.Customers;
using PriceRule.Application.PriceLists;
using PriceRule.Application.Promotions;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class ConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Overlapping_lists_activated_at_once_end_with_only_one_active()
    {
        var group = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync();
        var drafts = new List<PriceListDto>();
        for (var i = 0; i < 6; i++)
        {
            drafts.Add(await _api.CreatePriceListAsync(group.Id, Day(i), null, (product.Id, 10m - i)));
        }

        var responses = await Task.WhenAll(drafts.Select(d => _api.As($"user{d.Id}").PostActivateListAsync(d.Id)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        var active = await _api.ListAsync<PriceListSummaryDto>($"/api/price-lists?customerGroupId={group.Id}&status=Active");
        Assert.Single(active.Items);
        Assert.Single(factory.Events.Received<PriceListActivated>(), e => e.CustomerGroupId == group.Id);
    }

    [Fact]
    public async Task The_same_list_activated_twice_at_once_is_activated_once()
    {
        var group = await _api.CreateGroupAsync();
        var list = await _api.CreatePriceListAsync(group.Id, Today, null, ((await _api.CreateProductAsync()).Id, 9m));

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _api.PostActivateListAsync(list.Id)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(factory.Events.Received<PriceListActivated>(), e => e.PriceListId == list.Id);
    }

    [Fact]
    public async Task Overlapping_customer_prices_created_at_once_keep_only_one()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            _api.Client.PostJsonAsync("/api/customer-prices", new CreateCustomerPriceRequest(customer.Id, product.Id, 9m - i, Day(i), Day(30)))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Single((await _api.ListAsync<CustomerPriceDto>($"/api/customer-prices?customerId={customer.Id}")).Items);
    }

    [Fact]
    public async Task A_promotion_activated_twice_at_once_starts_once()
    {
        var promotion = await _api.CreatePromotionAsync(Promotion(categoryId: (await _api.CreateCategoryAsync()).Id));

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _api.PostActivatePromotionAsync(promotion.Id)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(factory.Events.Received<PromotionStarted>(), e => e.PromotionId == promotion.Id);
    }

    [Fact]
    public async Task Schedule_runs_at_once_start_each_promotion_once()
    {
        await using var own = new ApiFactory();
        var api = own.Api();
        var category = await api.CreateCategoryAsync();
        var promotions = new List<PromotionDto>();
        for (var i = 0; i < 3; i++)
        {
            promotions.Add(await api.PublishAsync(Promotion(categoryId: category.Id, starts: 1, ends: 10)));
        }

        own.Time.Advance(TimeSpan.FromDays(1));
        var runs = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            await (await api.Client.PostAsync("/api/promotions/run-schedule", null)).ReadAsync<ScheduleRunDto>()));

        Assert.Equal(promotions.Select(p => p.Code).Order(), runs.SelectMany(r => r.Started).Order());
        Assert.Equal(3, own.Events.Received<PromotionStarted>().Count);
        var running = await api.ListAsync<PromotionDto>($"/api/promotions?status={PromotionStatus.Running}");
        Assert.Equal(3, running.TotalCount);
    }
}
