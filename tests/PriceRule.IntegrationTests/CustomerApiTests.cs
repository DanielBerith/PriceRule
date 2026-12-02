using System.Net;
using PriceRule.Application.Customers;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class CustomerApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private Task<HttpResponseMessage> PostPriceAsync(int customerId, int productId, decimal price, DateOnly from, DateOnly? to = null) =>
        _api.Client.PostJsonAsync("/api/customer-prices", new CreateCustomerPriceRequest(customerId, productId, price, from, to));

    [Fact]
    public async Task A_customer_joins_a_group_and_the_group_counts_its_customers()
    {
        var group = await _api.CreateGroupAsync();

        var customer = await _api.CreateCustomerAsync(group.Id);
        var counted = await _api.Client.GetOkAsync<CustomerGroupDto>($"/api/customer-groups/{group.Id}");

        Assert.Equal((group.Id, group.Code), (customer.CustomerGroupId, customer.CustomerGroupCode));
        Assert.Equal(1, counted.CustomerCount);
    }

    [Fact]
    public async Task A_customer_needs_an_existing_group() =>
        await (await _api.Client.PostJsonAsync("/api/customers", new CreateCustomerRequest(UniqueCode("C"), "Customer 001", 99999))).ProblemAsync(HttpStatusCode.NotFound);

    [Fact]
    public async Task A_customer_number_is_unique()
    {
        var customer = await _api.CreateCustomerAsync();

        var response = await _api.Client.PostJsonAsync("/api/customers", new CreateCustomerRequest(customer.Number, "Customer 002", null));

        await response.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_customer_leaves_their_group()
    {
        var customer = await _api.CreateGroupCustomerAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/customers/{customer.Id}", new UpdateCustomerRequest("Customer 001", null))).ReadAsync<CustomerDto>();

        Assert.Null(updated.CustomerGroupId);
        Assert.Null(updated.CustomerGroupCode);
    }

    [Fact]
    public async Task Customers_are_filtered_by_group_and_whether_they_have_one()
    {
        var group = await _api.CreateGroupAsync();
        var member = await _api.CreateCustomerAsync(group.Id);
        var loner = await _api.CreateCustomerAsync();

        var inGroup = await _api.ListAsync<CustomerDto>($"/api/customers?customerGroupId={group.Id}");
        var withoutGroup = await _api.ListAsync<CustomerDto>("/api/customers?hasGroup=false&pageSize=100");

        Assert.Equal([member.Id], inGroup.Items.Select(c => c.Id));
        Assert.Contains(withoutGroup.Items, c => c.Id == loner.Id);
        Assert.DoesNotContain(withoutGroup.Items, c => c.Id == member.Id);
    }

    [Fact]
    public async Task An_inactive_customer_can_be_reactivated()
    {
        var customer = await _api.CreateCustomerAsync();

        var inactive = await (await _api.Client.PostAsync($"/api/customers/{customer.Id}/deactivate", null)).ReadAsync<CustomerDto>();
        var active = await (await _api.Client.PostAsync($"/api/customers/{customer.Id}/activate", null)).ReadAsync<CustomerDto>();

        Assert.False(inactive.IsActive);
        Assert.True(active.IsActive);
    }

    [Fact]
    public async Task A_customer_price_is_agreed_for_a_period()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync(129m);

        var price = await (await PostPriceAsync(customer.Id, product.Id, 99m, Day(-10), Day(20))).ReadAsync<CustomerPriceDto>(HttpStatusCode.Created);

        Assert.Equal((customer.Number, product.Sku, 99m, 129m, true), (price.CustomerNumber, price.Sku, price.UnitPrice, price.BasePrice, price.IsValidToday));
    }

    [Fact]
    public async Task Customer_prices_for_the_same_product_cannot_overlap()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();
        var first = await (await PostPriceAsync(customer.Id, product.Id, 9m, Day(0), Day(30))).ReadAsync<CustomerPriceDto>(HttpStatusCode.Created);

        var overlapping = await PostPriceAsync(customer.Id, product.Id, 8m, Day(30));
        var after = await PostPriceAsync(customer.Id, product.Id, 8m, Day(31));

        var problem = await overlapping.ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("customer_price_overlap", problem.Code());
        Assert.Equal($"Customer price {first.Id} for the same customer and product already applies from 2026-03-16 to 2026-04-15.", problem.GetProperty("detail").GetString());
        await after.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_customer_price_can_be_changed_without_clashing_with_itself()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();
        var price = await (await PostPriceAsync(customer.Id, product.Id, 9m, Day(0), Day(30))).ReadAsync<CustomerPriceDto>(HttpStatusCode.Created);

        var changed = await (await _api.Client.PutJsonAsync($"/api/customer-prices/{price.Id}", new UpdateCustomerPriceRequest(8.5m, Day(0), Day(60)))).ReadAsync<CustomerPriceDto>();

        Assert.Equal((8.5m, Day(60)), (changed.UnitPrice, changed.ValidTo));
    }

    [Fact]
    public async Task A_customer_price_can_be_withdrawn()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();
        var price = await (await PostPriceAsync(customer.Id, product.Id, 9m, Day(0))).ReadAsync<CustomerPriceDto>(HttpStatusCode.Created);

        var deleted = await _api.Client.DeleteAsync($"/api/customer-prices/{price.Id}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await (await _api.Client.GetAsync($"/api/customer-prices/{price.Id}")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Customer_prices_are_listed_by_the_date_they_apply()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();
        var past = await (await PostPriceAsync(customer.Id, product.Id, 9m, Day(-60), Day(-1))).ReadAsync<CustomerPriceDto>(HttpStatusCode.Created);
        var current = await (await PostPriceAsync(customer.Id, product.Id, 8m, Day(0))).ReadAsync<CustomerPriceDto>(HttpStatusCode.Created);

        var all = await _api.ListAsync<CustomerPriceDto>($"/api/customer-prices?customerId={customer.Id}");
        var today = await _api.ListAsync<CustomerPriceDto>($"/api/customer-prices?customerId={customer.Id}&validOn={Today:yyyy-MM-dd}");

        Assert.Equal([past.Id, current.Id], all.Items.Select(p => p.Id));
        Assert.Equal([current.Id], today.Items.Select(p => p.Id));
        Assert.False(all.Items[0].IsValidToday);
    }

    [Fact]
    public async Task A_customer_price_needs_an_existing_customer_and_product()
    {
        var product = await _api.CreateProductAsync();
        var customer = await _api.CreateCustomerAsync();

        await (await PostPriceAsync(99999, product.Id, 9m, Day(0))).ProblemAsync(HttpStatusCode.NotFound);
        await (await PostPriceAsync(customer.Id, 99999, 9m, Day(0))).ProblemAsync(HttpStatusCode.NotFound);
    }
}
