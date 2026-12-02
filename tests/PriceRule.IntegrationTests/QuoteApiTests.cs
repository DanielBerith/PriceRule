using System.Net;
using PriceRule.Application.Customers;
using PriceRule.Application.Quotes;
using PriceRule.Domain.Pricing;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

/// <summary>
/// Quotes through the API. Each test prices products of its own for a customer in a group of its own, so the
/// group price list decides; tests that need a general price list run against a database of their own.
/// </summary>
public class QuoteApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_group_customer_gets_the_group_price_with_the_reason()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var product = await _api.CreateProductAsync(24m);
        var list = await _api.GroupListAsync(customer.CustomerGroupId!.Value, (product.Id, 20m));

        var quote = await _api.QuoteAsync(customer.Id, (product.Id, 3));

        var line = Assert.Single(quote.Lines);
        Assert.Equal((PricingRule.GroupPriceList, 20m, 60m), (line.PriceSource, line.NetUnitPrice, line.NetAmount));
        Assert.Equal([list.Code, product.Sku], line.Rules.Select(r => r.Reference));
        Assert.Equal([true, false], line.Rules.Select(r => r.Applied));
        Assert.Equal((customer.Number, customer.CustomerGroupCode), (quote.CustomerNumber, quote.CustomerGroupCode));
        Assert.Equal([list.Code], quote.RulesApplied);
    }

    [Fact]
    public async Task A_customer_price_beats_the_group_list_and_is_net()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var product = await _api.CreateProductAsync(129m);
        await _api.GroupListAsync(customer.CustomerGroupId!.Value, (product.Id, 110m));
        await _api.Client.PostJsonAsync("/api/customer-prices", new CreateCustomerPriceRequest(customer.Id, product.Id, 99m, Day(-1), null));
        await _api.PublishAsync(Promotion(50m, productIds: [product.Id]));

        var line = Assert.Single((await _api.QuoteAsync(customer.Id, (product.Id, 1))).Lines);

        Assert.Equal((PricingRule.CustomerPrice, 99m), (line.PriceSource, line.NetUnitPrice));
        Assert.Equal(
            [(PricingRule.CustomerPrice, true), (PricingRule.GroupPriceList, false), (PricingRule.BasePrice, false), (PricingRule.Promotion, false)],
            line.Rules.Select(r => (r.Rule, r.Applied)));
    }

    [Fact]
    public async Task Volume_breaks_and_promotions_follow_the_list_price()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var category = await _api.CreateCategoryAsync();
        var product = await _api.CreateProductAsync(24m, category.Id);
        var list = await _api.CreatePriceListAsync(customer.CustomerGroupId, Today);
        await _api.SetEntryAsync(list.Id, product.Id, 22m, (10, 20m), (50, 18.5m));
        await _api.ActivateListAsync(list.Id);
        var sale = await _api.PublishAsync(Promotion(10m, categoryId: category.Id));

        var line = Assert.Single((await _api.QuoteAsync(customer.Id, (product.Id, 12))).Lines);

        Assert.Equal((22m, 20m, 18m), (line.ListUnitPrice, line.UnitPrice, line.NetUnitPrice));
        Assert.Equal((264m, 48m, 216m), (line.GrossAmount, line.DiscountAmount, line.NetAmount));
        Assert.Equal($"{list.Code} 22.00, then {list.Code} from 10 20.00, then {sale.Code} 18.00", line.Summary);
        Assert.Contains(line.Rules, r => r is { Rule: PricingRule.VolumeBreak, Applied: false } && r.Reason == "From 50 units the price would be 18.50; the line has 12.");
    }

    [Fact]
    public async Task An_exclusive_promotion_replaces_smaller_combinable_ones()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var category = await _api.CreateCategoryAsync();
        var product = await _api.CreateProductAsync(10m, category.Id);
        await _api.GroupListAsync(customer.CustomerGroupId!.Value, (product.Id, 6.8m));
        var combinable = await _api.PublishAsync(Promotion(0.5m, Domain.Promotions.DiscountType.FixedAmount, productIds: [product.Id]));
        var exclusive = await _api.PublishAsync(Promotion(15m, categoryId: category.Id, exclusive: true));

        var line = Assert.Single((await _api.QuoteAsync(customer.Id, (product.Id, 1))).Lines);

        Assert.Equal(5.78m, line.NetUnitPrice);
        Assert.True(line.Rules.Single(r => r.Reference == exclusive.Code).Applied);
        Assert.False(line.Rules.Single(r => r.Reference == combinable.Code).Applied);
    }

    [Fact]
    public async Task Group_and_quantity_limits_are_explained()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var otherGroup = await _api.CreateGroupAsync();
        var product = await _api.CreateProductAsync(10m);
        await _api.GroupListAsync(customer.CustomerGroupId!.Value, (product.Id, 10m));
        await _api.PublishAsync(Promotion(10m, productIds: [product.Id], groupId: otherGroup.Id));
        await _api.PublishAsync(Promotion(5m, productIds: [product.Id], minQuantity: 20));

        var line = Assert.Single((await _api.QuoteAsync(customer.Id, (product.Id, 19))).Lines);

        Assert.Equal(10m, line.NetUnitPrice);
        var reasons = line.Rules.Where(r => r.Rule == PricingRule.Promotion).Select(r => r.Reason).ToList();
        Assert.Contains($"is only for customer group {otherGroup.Code}.", reasons[0], StringComparison.Ordinal);
        Assert.Contains("needs at least 20 units on the line; this line has 19.", reasons[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Draft_promotions_and_lists_are_ignored()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var product = await _api.CreateProductAsync(12m);
        await _api.CreatePriceListAsync(customer.CustomerGroupId, Today, null, (product.Id, 5m));
        await _api.CreatePromotionAsync(Promotion(50m, productIds: [product.Id]));

        var line = Assert.Single((await _api.QuoteAsync(customer.Id, (product.Id, 1))).Lines);

        Assert.Equal((PricingRule.BasePrice, 12m), (line.PriceSource, line.NetUnitPrice));
        Assert.Contains("No price list for customer group", line.Rules[0].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_quote_for_a_later_date_uses_the_lists_and_promotions_of_that_date()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var product = await _api.CreateProductAsync(12m);
        var current = await _api.GroupListAsync(customer.CustomerGroupId!.Value, (product.Id, 10m));
        await _api.Client.PostJsonAsync($"/api/price-lists/{current.Id}/end", new Application.PriceLists.EndPriceListRequest(Day(29)));
        var next = await _api.ActivateListAsync((await _api.CreatePriceListAsync(customer.CustomerGroupId, Day(30), null, (product.Id, 11m))).Id);
        await _api.PublishAsync(Promotion(10m, productIds: [product.Id], starts: 30, ends: 40));

        var today = await _api.QuoteAsync(customer.Id, (product.Id, 1));
        var later = await (await _api.PostQuoteAsync(customer.Id, Day(35), (product.Id, 1))).ReadAsync<QuoteDto>();

        Assert.Equal(10m, today.NetTotal);
        Assert.Equal(Day(35), later.Date);
        Assert.Equal(9.9m, later.NetTotal);
        Assert.Equal(next.Code, later.Lines[0].Rules[0].Reference);
    }

    [Fact]
    public async Task Lines_can_name_products_by_sku_in_any_case()
    {
        var product = await _api.CreateProductAsync(12m);

        var response = await _api.Client.PostJsonAsync("/api/quotes", new QuoteRequest(null, null, [new QuoteLineRequest(null, $" {product.Sku.ToLowerInvariant()} ", 2)]));

        var quote = await response.ReadAsync<QuoteDto>();
        Assert.Equal((product.Id, 24m), (quote.Lines[0].ProductId, quote.NetTotal));
        Assert.Null(quote.CustomerId);
    }

    [Fact]
    public async Task Unknown_products_are_reported_by_line()
    {
        var response = await _api.Client.PostJsonAsync("/api/quotes", new QuoteRequest(null, null, [new QuoteLineRequest(null, "NO-SUCH-SKU", 1), new QuoteLineRequest(99999, null, 1)]));

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(["There is no product with SKU NO-SUCH-SKU."], problem.FieldErrors("lines[0].sku"));
        Assert.Equal(["There is no product 99999."], problem.FieldErrors("lines[1].productId"));
    }

    [Fact]
    public async Task The_same_product_on_two_lines_is_a_broken_rule()
    {
        var product = await _api.CreateProductAsync();

        var problem = await (await _api.PostQuoteAsync(null, null, (product.Id, 1), (product.Id, 2))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("duplicate_product", problem.Code());
    }

    [Fact]
    public async Task Inactive_customers_and_products_cannot_be_quoted()
    {
        var customer = await _api.CreateCustomerAsync();
        var product = await _api.CreateProductAsync();
        await _api.Client.PostAsync($"/api/customers/{customer.Id}/deactivate", null);
        var retired = await _api.CreateProductAsync();
        await _api.Client.PostAsync($"/api/products/{retired.Id}/deactivate", null);

        Assert.Equal("customer_inactive", (await (await _api.PostQuoteAsync(customer.Id, null, (product.Id, 1))).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("product_inactive", (await (await _api.PostQuoteAsync(null, null, (retired.Id, 1))).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task An_unknown_customer_is_not_found()
    {
        var product = await _api.CreateProductAsync();

        await (await _api.PostQuoteAsync(99999, null, (product.Id, 1))).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_product_price_is_one_quote_line()
    {
        var customer = await _api.CreateGroupCustomerAsync();
        var product = await _api.CreateProductAsync(24m);
        await _api.GroupListAsync(customer.CustomerGroupId!.Value, (product.Id, 20m));

        var line = await _api.Client.GetOkAsync<QuoteLineDto>($"/api/products/{product.Id}/price?customerId={customer.Id}&quantity=5");

        Assert.Equal((1, 5, 20m, 100m), (line.LineNumber, line.Quantity, line.NetUnitPrice, line.NetAmount));
    }

    [Fact]
    public async Task A_product_price_defaults_to_one_unit_without_a_customer()
    {
        var product = await _api.CreateProductAsync(24m);

        var line = await _api.Client.GetOkAsync<QuoteLineDto>($"/api/products/{product.Id}/price");

        Assert.Equal((1, PricingRule.BasePrice, 24m), (line.Quantity, line.PriceSource, line.NetAmount));
    }

    [Fact]
    public async Task Quoting_changes_nothing()
    {
        var product = await _api.CreateProductAsync();
        var before = await factory.WithDbContextAsync(db => Task.FromResult(db.AuditEntries.Count()));

        await _api.QuoteAsync(null, (product.Id, 1));

        Assert.Equal(before, await factory.WithDbContextAsync(db => Task.FromResult(db.AuditEntries.Count())));
    }

    [Fact]
    public async Task The_general_list_applies_to_customers_without_a_group_price()
    {
        await using var own = new ApiFactory();
        var api = own.Api();
        var customer = await api.CreateGroupCustomerAsync();
        var covered = await api.CreateProductAsync(24m);
        var uncovered = await api.CreateProductAsync(12m);
        var general = await api.ActivateListAsync((await api.CreatePriceListAsync(null, Today, null, (covered.Id, 22m), (uncovered.Id, 11m))).Id);
        var group = await api.GroupListAsync(customer.CustomerGroupId!.Value, (covered.Id, 20m));

        var quote = await api.QuoteAsync(customer.Id, (covered.Id, 1), (uncovered.Id, 1));

        Assert.Equal([(PricingRule.GroupPriceList, 20m), (PricingRule.GeneralPriceList, 11m)], quote.Lines.Select(l => (l.PriceSource, l.NetUnitPrice)));
        Assert.Equal($"Price list {group.Code}, the price list of customer group {customer.CustomerGroupCode}, has no price for {uncovered.Sku}.", quote.Lines[1].Rules[0].Reason);
        Assert.Equal([group.Code, general.Code], quote.RulesApplied);
        Assert.Equal((2, 2, 31m), (quote.LineCount, quote.Quantity, quote.NetTotal));
    }
}
