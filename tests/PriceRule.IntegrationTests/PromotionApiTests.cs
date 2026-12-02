using System.Net;
using PriceRule.Application.Promotions;
using PriceRule.Domain.Promotions;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class PromotionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private static async Task<ScheduleRunDto> RunScheduleAsync(TestApi api) =>
        await (await api.Client.PostAsync("/api/promotions/run-schedule", null)).ReadAsync<ScheduleRunDto>();

    [Fact]
    public async Task A_new_promotion_is_a_draft_that_does_not_apply()
    {
        var category = await _api.CreateCategoryAsync();

        var promotion = await _api.CreatePromotionAsync(Promotion(15m, categoryId: category.Id, exclusive: true));

        Assert.Equal((PromotionStatus.Draft, PromotionTarget.Category, true, false), (promotion.Status, promotion.Target, promotion.IsExclusive, promotion.AppliesToday));
        Assert.Equal("15% off", promotion.Description);
    }

    [Fact]
    public async Task Activating_on_the_first_day_starts_it_and_raises_an_event()
    {
        var category = await _api.CreateCategoryAsync();
        var promotion = await _api.CreatePromotionAsync(Promotion(categoryId: category.Id));

        var running = await (await _api.As("user4").PostActivatePromotionAsync(promotion.Id)).ReadAsync<PromotionDto>();

        Assert.Equal((PromotionStatus.Running, true, "user4"), (running.Status, running.AppliesToday, running.ActivatedBy));
        var started = Assert.Single(factory.Events.Received<PromotionStarted>(), e => e.PromotionId == promotion.Id);
        Assert.Equal((Day(0), Day(30)), (started.StartsOn, started.EndsOn));
    }

    [Fact]
    public async Task Activating_before_the_first_day_schedules_it()
    {
        var category = await _api.CreateCategoryAsync();

        var scheduled = await _api.PublishAsync(Promotion(categoryId: category.Id, starts: 5, ends: 10));

        Assert.Equal(PromotionStatus.Scheduled, scheduled.Status);
        Assert.Null(scheduled.StartedAt);
        Assert.DoesNotContain(factory.Events.Received<PromotionStarted>(), e => e.PromotionId == scheduled.Id);
    }

    [Fact]
    public async Task Activating_twice_is_an_invalid_transition()
    {
        var running = await _api.PublishAsync(Promotion(categoryId: (await _api.CreateCategoryAsync()).Id));

        var problem = await (await _api.PostActivatePromotionAsync(running.Id)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Promotion cannot move from Running to Running.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_promotion_that_has_already_ended_cannot_be_activated()
    {
        var promotion = await _api.CreatePromotionAsync(Promotion(categoryId: (await _api.CreateCategoryAsync()).Id, starts: -10, ends: -1));

        Assert.Equal("promotion_expired", (await (await _api.PostActivatePromotionAsync(promotion.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Cancelling_a_running_promotion_records_why_and_raises_an_ended_event()
    {
        var running = await _api.PublishAsync(Promotion(categoryId: (await _api.CreateCategoryAsync()).Id));

        var cancelled = await (await _api.As("user3").Client.PostJsonAsync($"/api/promotions/{running.Id}/cancel", new CancelPromotionRequest("Stock sold out"))).ReadAsync<PromotionDto>();

        Assert.Equal((PromotionStatus.Cancelled, "user3", "Stock sold out", false), (cancelled.Status, cancelled.CancelledBy, cancelled.CancellationReason, cancelled.AppliesToday));
        Assert.True(Assert.Single(factory.Events.Received<PromotionEnded>(), e => e.PromotionId == running.Id).WasCancelled);
    }

    [Fact]
    public async Task A_draft_can_be_cancelled_without_a_body()
    {
        var draft = await _api.CreatePromotionAsync(Promotion(categoryId: (await _api.CreateCategoryAsync()).Id));

        var cancelled = await (await _api.Client.PostAsync($"/api/promotions/{draft.Id}/cancel", null)).ReadAsync<PromotionDto>();

        Assert.Equal(PromotionStatus.Cancelled, cancelled.Status);
        Assert.Null(cancelled.CancellationReason);
    }

    [Fact]
    public async Task Only_a_draft_can_be_changed()
    {
        var category = await _api.CreateCategoryAsync();
        var draft = await _api.CreatePromotionAsync(Promotion(categoryId: category.Id));
        var update = new UpdatePromotionRequest("Renamed", DiscountType.FixedAmount, 2m, Day(1), Day(5), PromotionTarget.Category, CategoryId: category.Id, MinQuantity: 3);

        var changed = await (await _api.Client.PutJsonAsync($"/api/promotions/{draft.Id}", update)).ReadAsync<PromotionDto>();
        await _api.PostActivatePromotionAsync(draft.Id);
        var problem = await (await _api.Client.PutJsonAsync($"/api/promotions/{draft.Id}", update)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(("Renamed", "2.00 off each unit", 3), (changed.Name, changed.Description, changed.MinQuantity));
        Assert.Equal("promotion_not_draft", problem.Code());
    }

    [Fact]
    public async Task References_to_unknown_records_are_not_found()
    {
        await (await _api.PostPromotionAsync(Promotion(categoryId: 99999))).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.PostPromotionAsync(Promotion(productIds: [99999]))).ProblemAsync(HttpStatusCode.NotFound);
        var group = Promotion(categoryId: (await _api.CreateCategoryAsync()).Id, groupId: 99999);
        var problem = await (await _api.PostPromotionAsync(group)).ProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal("Customer group 99999 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Invalid_terms_are_reported_by_field()
    {
        var request = Promotion(150m, productIds: []) with { EndsOn = Day(-1) };

        var problem = await (await _api.PostPromotionAsync(request)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be at most 100."], problem.FieldErrors("value"));
        Assert.Equal(["Must be on or after startsOn."], problem.FieldErrors("endsOn"));
        Assert.Equal(["Required when the target is Products."], problem.FieldErrors("productIds"));
    }

    [Fact]
    public async Task Promotions_are_filtered_by_status_type_and_running_date()
    {
        var category = await _api.CreateCategoryAsync();
        var running = await _api.PublishAsync(Promotion(categoryId: category.Id, exclusive: true));
        var scheduled = await _api.PublishAsync(Promotion(2m, DiscountType.FixedAmount, categoryId: category.Id, starts: 40, ends: 50));
        await _api.CreatePromotionAsync(Promotion(categoryId: category.Id));

        var inCategory = await _api.ListAsync<PromotionDto>($"/api/promotions?categoryId={category.Id}");
        var fixedAmounts = await _api.ListAsync<PromotionDto>($"/api/promotions?categoryId={category.Id}&discountType=FixedAmount");
        var exclusive = await _api.ListAsync<PromotionDto>($"/api/promotions?categoryId={category.Id}&isExclusive=true");
        var onDay45 = await _api.ListAsync<PromotionDto>($"/api/promotions?categoryId={category.Id}&runsOn={Day(45):yyyy-MM-dd}");
        var drafts = await _api.ListAsync<PromotionDto>($"/api/promotions?categoryId={category.Id}&status=Draft");

        Assert.Equal(3, inCategory.TotalCount);
        Assert.Equal([scheduled.Id], fixedAmounts.Items.Select(p => p.Id));
        Assert.Equal([running.Id], exclusive.Items.Select(p => p.Id));
        Assert.Equal([scheduled.Id], onDay45.Items.Select(p => p.Id));
        Assert.Single(drafts.Items);
    }

    [Fact]
    public async Task The_schedule_starts_and_ends_promotions_as_the_days_pass()
    {
        await using var own = new ApiFactory();
        var api = own.Api();
        var category = await api.CreateCategoryAsync();
        var promotion = await api.PublishAsync(Promotion(categoryId: category.Id, starts: 2, ends: 4));

        var beforeStart = await RunScheduleAsync(api);
        own.Time.Advance(TimeSpan.FromDays(2));
        var startDay = await RunScheduleAsync(api);
        var sameDayAgain = await RunScheduleAsync(api);
        own.Time.Advance(TimeSpan.FromDays(3));
        var afterEnd = await RunScheduleAsync(api);

        Assert.Empty(beforeStart.Started);
        Assert.Equal([promotion.Code], startDay.Started);
        Assert.Empty(sameDayAgain.Started);
        Assert.Equal((Day(5), promotion.Code), (afterEnd.Date, Assert.Single(afterEnd.Ended)));
        Assert.Single(own.Events.Received<PromotionStarted>());
        Assert.False(Assert.Single(own.Events.Received<PromotionEnded>()).WasCancelled);
        Assert.Equal(PromotionStatus.Ended, (await api.Client.GetOkAsync<PromotionDto>($"/api/promotions/{promotion.Id}")).Status);
    }
}
