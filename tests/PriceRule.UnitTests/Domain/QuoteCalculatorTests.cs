using PriceRule.Domain.Common;
using PriceRule.Domain.Pricing;
using PriceRule.Domain.Promotions;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class QuoteCalculatorTests
{
    private static readonly PriceRule.Domain.Catalogue.Product Hammer = Product(1, 24m, Tools, "TL-HAMMER");
    private static readonly PriceRule.Domain.Catalogue.Product Drill = Product(2, 129m, Tools, "TL-DRILL");
    private static readonly PriceRule.Domain.Catalogue.Product Gloves = Product(8, 7.2m, Safety, "SF-GLOVES");

    private static readonly PriceRule.Domain.PriceLists.PriceList General = Active(
        1,
        "GEN",
        prices: [Price(Hammer, 22m, From(10, 20m), From(50, 18.5m)), Price(Drill, 119m, From(5, 112m)), Price(Gloves, 6.8m)]);

    private static readonly Promotion ToolsSale = Published(1, "SPRING-TOOLS", Terms(target: PromotionTarget.Category, categoryId: Tools, starts: -7, ends: 21));

    [Fact]
    public void Each_line_goes_list_price_then_volume_break_then_promotion()
    {
        var line = QuoteCalculator.PriceLine(Context(generalList: General, promotions: [ToolsSale]), new BasketLine(Hammer, 12), 1);

        Assert.Equal((PricingRule.GeneralPriceList, 22m, 20m, 18m), (line.PriceSource, line.ListUnitPrice, line.UnitPrice, line.NetUnitPrice));
        Assert.Equal((264m, 48m, 216m), (line.GrossAmount, line.DiscountAmount, line.NetAmount));
        Assert.Equal("GEN 22.00, then GEN from 10 20.00, then SPRING-TOOLS 18.00", line.Summary);
    }

    [Fact]
    public void The_next_volume_break_is_pointed_out()
    {
        var line = QuoteCalculator.PriceLine(Context(generalList: General), new BasketLine(Hammer, 12), 1);

        var next = line.Rules.Single(r => r is { Rule: PricingRule.VolumeBreak, Applied: false });
        Assert.Equal("GEN from 50", next.Reference);
        Assert.Equal("From 50 units the price would be 18.50; the line has 12.", next.Reason);
    }

    [Fact]
    public void The_applied_volume_break_says_what_it_replaced()
    {
        var line = QuoteCalculator.PriceLine(Context(generalList: General), new BasketLine(Drill, 5), 1);

        var applied = line.Rules.Single(r => r is { Rule: PricingRule.VolumeBreak, Applied: true });
        Assert.Equal("From 5 units price list GEN has 112.00 instead of 119.00; the line has 5.", applied.Reason);
        Assert.DoesNotContain(line.Rules, r => r is { Rule: PricingRule.VolumeBreak, Applied: false });
    }

    [Fact]
    public void A_price_without_breaks_has_no_volume_break_step()
    {
        var line = QuoteCalculator.PriceLine(Context(generalList: General), new BasketLine(Gloves, 500), 1);

        Assert.DoesNotContain(line.Rules, r => r.Rule == PricingRule.VolumeBreak);
        Assert.Equal(6.8m, line.UnitPrice);
    }

    [Fact]
    public void A_customer_price_line_is_net()
    {
        var customer = Customer(4, Trade);
        var context = Context(customer, Group(Trade, "TRADE"), [CustomerPrice(1, customer, Drill, 99m)], generalList: General, promotions: [ToolsSale]);

        var line = QuoteCalculator.PriceLine(context, new BasketLine(Drill, 6), 1);

        Assert.Equal((PricingRule.CustomerPrice, 99m, 99m, 99m), (line.PriceSource, line.ListUnitPrice, line.UnitPrice, line.NetUnitPrice));
        Assert.Equal(0m, line.DiscountAmount);
        Assert.Equal("C-004 99.00", line.Summary);
    }

    [Fact]
    public void A_basket_adds_up_its_lines()
    {
        var basket = QuoteCalculator.Quote(
            Context(generalList: General, promotions: [ToolsSale]),
            [new BasketLine(Hammer, 12), new BasketLine(Gloves, 2), new BasketLine(Drill, 1)]);

        Assert.Equal([1, 2, 3], basket.Lines.Select(l => l.LineNumber));
        Assert.Equal(15, basket.Quantity);
        Assert.Equal(264m + 13.6m + 119m, basket.GrossTotal);
        Assert.Equal(216m + 13.6m + 107.1m, basket.NetTotal);
        Assert.Equal(basket.GrossTotal - basket.NetTotal, basket.DiscountTotal);
        Assert.Equal(Today, basket.Date);
    }

    [Fact]
    public void An_empty_basket_is_rejected() =>
        Assert.Equal("invalid_basket", CodeOf(() => QuoteCalculator.Quote(Context(), [])));

    [Fact]
    public void A_basket_has_at_most_100_lines()
    {
        var lines = Enumerable.Range(1, 101).Select(i => new BasketLine(Product(i), 1)).ToList();

        Assert.Equal("invalid_basket", CodeOf(() => QuoteCalculator.Quote(Context(), lines)));
    }

    [Fact]
    public void A_product_is_quoted_on_one_line_only()
    {
        var exception = Assert.Throws<BusinessRuleException>(() =>
            QuoteCalculator.Quote(Context(), [new BasketLine(Hammer, 1), new BasketLine(Drill, 1), new BasketLine(Hammer, 2)]));

        Assert.Equal("duplicate_product", exception.Code);
        Assert.Equal("Product TL-HAMMER is on more than one line; put the whole quantity on one line.", exception.Message);
    }

    [Fact]
    public void An_inactive_customer_cannot_be_quoted()
    {
        var customer = Customer(6);
        customer.Deactivate();

        Assert.Equal("customer_inactive", CodeOf(() => QuoteCalculator.Quote(Context(customer), [new BasketLine(Hammer, 1)])));
    }

    [Fact]
    public void An_inactive_product_cannot_be_quoted()
    {
        var plane = Product(5, 35m);
        plane.Deactivate();

        Assert.Equal("product_inactive", CodeOf(() => QuoteCalculator.Quote(Context(), [new BasketLine(plane, 1)])));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public void The_quantity_is_between_1_and_100000(int quantity) =>
        Assert.Equal("out_of_range", CodeOf(() => QuoteCalculator.PriceLine(Context(), new BasketLine(Hammer, quantity), 1)));

    [Fact]
    public void A_quote_for_another_date_uses_what_applies_then()
    {
        var context = Context(generalList: General, promotions: [ToolsSale], date: Day(30));

        var line = QuoteCalculator.PriceLine(context, new BasketLine(Hammer, 1), 1);

        Assert.Equal(22m, line.NetUnitPrice);
        Assert.Equal("Promotion SPRING-TOOLS runs from 2026-03-09 to 2026-04-06, not on 2026-04-15.", line.Rules.Single(r => r.Rule == PricingRule.Promotion).Reason);
    }

    [Fact]
    public void Only_applied_rules_are_in_the_applied_list()
    {
        var line = QuoteCalculator.PriceLine(Context(generalList: General, promotions: [ToolsSale]), new BasketLine(Hammer, 1), 1);

        Assert.Equal([PricingRule.GeneralPriceList, PricingRule.Promotion], line.AppliedRules.Select(r => r.Rule));
        Assert.Equal(4, line.Rules.Count);
    }

    [Fact]
    public void The_anonymous_context_has_no_customer_or_group()
    {
        var context = PricingContext.Anonymous(Today, General, [ToolsSale]);

        var line = QuoteCalculator.PriceLine(context, new BasketLine(Hammer, 1), 1);

        Assert.Null(context.Customer);
        Assert.Equal(19.8m, line.NetUnitPrice);
        Assert.Equal("1", context.CategoryCode(1));
    }
}
