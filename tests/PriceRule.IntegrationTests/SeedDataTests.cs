using System.Net;
using PriceRule.Application.Customers;
using PriceRule.Application.PriceLists;
using PriceRule.Application.Promotions;
using PriceRule.Application.Quotes;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Pricing;
using PriceRule.Domain.Promotions;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

/// <summary>The sample data, loaded as of the test clock, covers each pricing case.</summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<QuoteDto> QuoteAsync(string? customer, DateOnly? date, params (string Sku, int Quantity)[] lines)
    {
        int? customerId = customer is null
            ? null
            : (await _api.ListAsync<CustomerDto>($"/api/customers?search={customer}")).Items.Single().Id;
        var request = new QuoteRequest(customerId, date, lines.Select(l => new QuoteLineRequest(null, l.Sku, l.Quantity)).ToList());
        return await (await _api.Client.PostJsonAsync("/api/quotes", request)).ReadAsync<QuoteDto>();
    }

    private static QuoteLineDto Line(QuoteDto quote, string sku) => quote.Lines.Single(l => l.Sku == sku);

    [Fact]
    public async Task Price_lists_cover_past_current_next_group_and_draft()
    {
        var lists = (await _api.ListAsync<PriceListSummaryDto>("/api/price-lists?pageSize=50")).Items.ToDictionary(l => l.Code);

        Assert.Equal(PriceListStatus.Archived, lists["GEN-PREVIOUS"].Status);
        Assert.Equal((PriceListStatus.Active, true, (DateOnly?)Day(29)), (lists["GEN-CURRENT"].Status, lists["GEN-CURRENT"].IsInForceToday, lists["GEN-CURRENT"].ValidTo));
        Assert.Equal((PriceListStatus.Active, false, Day(30)), (lists["GEN-NEXT"].Status, lists["GEN-NEXT"].IsInForceToday, lists["GEN-NEXT"].ValidFrom));
        Assert.Equal("TRADE", lists["TRADE-2026"].CustomerGroupCode);
        Assert.Equal("WHOLESALE", lists["WHOLESALE-2026"].CustomerGroupCode);
        Assert.Equal(PriceListStatus.Draft, lists["WHOLESALE-NEXT"].Status);
    }

    [Fact]
    public async Task Promotions_cover_every_status()
    {
        var promotions = (await _api.ListAsync<PromotionDto>("/api/promotions?pageSize=50")).Items.ToDictionary(p => p.Code, p => p.Status);

        Assert.Equal(PromotionStatus.Running, promotions["SPRING-TOOLS"]);
        Assert.Equal(PromotionStatus.Scheduled, promotions["SUMMER-PAINT"]);
        Assert.Equal(PromotionStatus.Ended, promotions["WINTER-SALE"]);
        Assert.Equal(PromotionStatus.Cancelled, promotions["SAW-CLEARANCE"]);
        Assert.Equal(PromotionStatus.Draft, promotions["BRUSH-2"]);
    }

    [Fact]
    public async Task A_trade_customer_gets_trade_prices_breaks_and_limited_promotions()
    {
        var quote = await QuoteAsync("C-001", null, ("TL-HAMMER", 1), ("PT-WHITE-5L", 2), ("FS-SCREW-100", 300), ("TL-LEVEL", 1));

        Assert.Equal("TRADE-2026 20.00, then SPRING-TOOLS 18.00", Line(quote, "TL-HAMMER").Summary);
        Assert.Equal("GEN-CURRENT 39.00, then TRADE-PAINT 34.00", Line(quote, "PT-WHITE-5L").Summary);
        Assert.Equal("TRADE-2026 5.20, then TRADE-2026 from 50 4.60, then BULK-SCREWS 4.23", Line(quote, "FS-SCREW-100").Summary);
        Assert.Equal((PricingRule.BasePrice, 18.9m), (Line(quote, "TL-LEVEL").PriceSource, Line(quote, "TL-LEVEL").NetUnitPrice));
        Assert.Equal(18m + 68m + 1269m + 18.9m, quote.NetTotal);
    }

    [Fact]
    public async Task Exclusive_and_combinable_promotions_each_win_somewhere()
    {
        var quote = await QuoteAsync("C-003", null, ("SF-GLOVES", 1), ("TL-SAW", 1), ("TL-DRILL", 1));

        Assert.Equal("GEN-CURRENT 6.80, then SAFETY-15 5.78", Line(quote, "SF-GLOVES").Summary);
        Assert.Equal("GEN-CURRENT 30.00, then SAW-DRILL-5 25.00", Line(quote, "TL-SAW").Summary);
        Assert.Equal("GEN-CURRENT 119.00, then SPRING-TOOLS 107.10", Line(quote, "TL-DRILL").Summary);
    }

    [Fact]
    public async Task An_agreed_price_is_net_and_an_expired_one_is_ignored()
    {
        var quote = await QuoteAsync("C-004", null, ("TL-DRILL", 6), ("PT-WHITE-5L", 2));

        Assert.Equal((PricingRule.CustomerPrice, 99m), (Line(quote, "TL-DRILL").PriceSource, Line(quote, "TL-DRILL").NetUnitPrice));
        Assert.All(Line(quote, "TL-DRILL").Rules.Where(r => r.Rule == PricingRule.Promotion), r => Assert.False(r.Applied));
        Assert.Equal(PricingRule.GeneralPriceList, Line(quote, "PT-WHITE-5L").PriceSource);
    }

    [Fact]
    public async Task A_group_without_a_price_list_falls_back_to_general_prices()
    {
        var line = Line(await QuoteAsync("C-005", null, ("PT-BRUSH", 1)), "PT-BRUSH");

        Assert.Equal("No price list for customer group EDU is in force on 2026-03-16.", line.Rules[0].Reason);
        Assert.Equal(11m, line.NetUnitPrice);
    }

    [Fact]
    public async Task Next_month_brings_the_next_general_list_and_the_scheduled_sale()
    {
        var quote = await QuoteAsync("C-003", Day(35), ("PT-WHITE-5L", 4), ("TL-HAMMER", 1));

        Assert.Equal("GEN-NEXT 41.00, then GEN-NEXT from 4 38.00, then SUMMER-PAINT 30.40", Line(quote, "PT-WHITE-5L").Summary);
        Assert.Equal("GEN-NEXT 23.00", Line(quote, "TL-HAMMER").Summary);
    }

    [Fact]
    public async Task The_inactive_customer_and_product_cannot_be_quoted()
    {
        var customer = (await _api.ListAsync<CustomerDto>("/api/customers?isActive=false")).Items.Single();

        var response = await _api.Client.PostJsonAsync("/api/quotes", new QuoteRequest(customer.Id, null, [new QuoteLineRequest(null, "TL-SAW", 1)]));
        var plane = await _api.Client.PostJsonAsync("/api/quotes", new QuoteRequest(null, null, [new QuoteLineRequest(null, "TL-PLANE", 1)]));

        Assert.Equal("customer_inactive", (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("product_inactive", (await plane.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Customer_prices_include_current_expired_and_future_ones()
    {
        var prices = (await _api.ListAsync<CustomerPriceDto>("/api/customer-prices?pageSize=50")).Items;

        Assert.Equal(4, prices.Count);
        Assert.Equal(2, prices.Count(p => p.IsValidToday));
        Assert.Contains(prices, p => p.ValidTo == Day(-31));
        Assert.Contains(prices, p => p.ValidFrom == Day(30));
    }
}
