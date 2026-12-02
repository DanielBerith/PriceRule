using System.Net;
using System.Text;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Unknown_records_return_404_problem_details()
    {
        var problem = await (await _api.Client.GetAsync("/api/price-lists/424242")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal(404, problem.GetProperty("status").GetInt32());
        Assert.Equal("Not found.", problem.GetProperty("title").GetString());
        Assert.Equal("Price list 424242 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Invalid_input_returns_400_with_field_errors()
    {
        var problem = await (await _api.Client.GetAsync("/api/promotions?search=" + new string('x', 101) + "&pageSize=101")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.Equal(["Must be at most 100 characters."], problem.FieldErrors("search"));
        Assert.Equal(["Must be between 1 and 100."], problem.FieldErrors("pageSize"));
    }

    [Fact]
    public async Task Unreadable_bodies_and_query_values_return_400()
    {
        using var content = new StringContent("{ not json", Encoding.UTF8, "application/json");
        var body = await (await _api.Client.PostAsync("/api/quotes", content)).ProblemAsync(HttpStatusCode.BadRequest);
        var query = await (await _api.Client.GetAsync("/api/price-lists?status=Lost")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal("The request could not be read.", body.GetProperty("title").GetString());
        Assert.Equal("The request could not be read.", query.GetProperty("title").GetString());
        Assert.Contains("Lost", query.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Broken_business_rules_return_422_with_a_code()
    {
        var list = await _api.CreatePriceListAsync((await _api.CreateGroupAsync()).Id, Day(-30), Day(-1), ((await _api.CreateProductAsync()).Id, 9m));

        var problem = await (await _api.PostActivateListAsync(list.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("A business rule was broken.", problem.GetProperty("title").GetString());
        Assert.Equal("price_list_expired", problem.Code());
        Assert.Equal($"Price list {list.Code} applies from 2026-02-14 to 2026-03-15 and cannot be activated any more.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Invalid_status_changes_return_409_with_a_code()
    {
        var list = await _api.CreatePriceListAsync((await _api.CreateGroupAsync()).Id, Today);
        await _api.Client.PostAsync($"/api/price-lists/{list.Id}/archive", null);

        var problem = await (await _api.Client.PostAsync($"/api/price-lists/{list.Id}/archive", null)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Invalid status transition.", problem.GetProperty("title").GetString());
        Assert.Equal("invalid_status_transition", problem.Code());
    }

    [Fact]
    public async Task Duplicates_return_409_without_a_code()
    {
        var group = await _api.CreateGroupAsync();

        var problem = await (await _api.Client.PostJsonAsync("/api/customer-groups", new { code = group.Code, name = "Again" })).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Conflict.", problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty("code", out _));
    }
}
