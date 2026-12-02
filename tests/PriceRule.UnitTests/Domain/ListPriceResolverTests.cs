using PriceRule.Domain.Pricing;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class ListPriceResolverTests
{
    private static readonly PriceRule.Domain.Catalogue.Product Drill = Product(2, 129m, sku: "TL-DRILL");
    private static readonly PriceRule.Domain.Customers.CustomerGroup TradeGroup = Group(Trade, "TRADE");
    private static readonly PriceRule.Domain.Customers.Customer TradeCustomer = Customer(4, Trade);

    private static (ListPrice Price, List<RuleDecision> Decisions) Resolve(PriceRule.Domain.Pricing.PricingContext context)
    {
        var decisions = new List<RuleDecision>();
        return (ListPriceResolver.Resolve(context, Drill, decisions), decisions);
    }

    [Fact]
    public void A_customer_price_comes_before_every_price_list()
    {
        var (price, decisions) = Resolve(Context(
            TradeCustomer,
            TradeGroup,
            [CustomerPrice(1, TradeCustomer, Drill, 99m)],
            Active(2, "TRADE", Trade, prices: Price(Drill, 110m)),
            Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.Equal((PricingRule.CustomerPrice, 99m, true), (price.Source, price.UnitPrice, price.IsNet));
        Assert.Equal(
            [(PricingRule.CustomerPrice, true), (PricingRule.GroupPriceList, false), (PricingRule.GeneralPriceList, false), (PricingRule.BasePrice, false)],
            decisions.Select(d => (d.Rule, d.Applied)));
        Assert.Equal("Price list TRADE has 110.00, but the customer price takes precedence over the price list of customer group TRADE.", decisions[1].Reason);
    }

    [Fact]
    public void A_customer_price_outside_its_period_is_not_used()
    {
        var expired = CustomerPrice(1, TradeCustomer, Drill, 99m, -60, -1);

        var (price, decisions) = Resolve(Context(TradeCustomer, TradeGroup, [expired], generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.Equal(PricingRule.GeneralPriceList, price.Source);
        Assert.DoesNotContain(decisions, d => d.Rule == PricingRule.CustomerPrice);
    }

    [Fact]
    public void Another_customer_s_price_is_not_used()
    {
        var other = CustomerPrice(1, Customer(9), Drill, 50m);

        var (price, _) = Resolve(Context(TradeCustomer, TradeGroup, [other]));

        Assert.Equal((PricingRule.BasePrice, 129m), (price.Source, price.UnitPrice));
    }

    [Fact]
    public void The_group_list_comes_before_the_general_list()
    {
        var trade = Active(2, "TRADE", Trade, prices: Price(Drill, 110m, From(5, 104m)));

        var (price, decisions) = Resolve(Context(TradeCustomer, TradeGroup, groupList: trade, generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.Equal((PricingRule.GroupPriceList, 110m), (price.Source, price.UnitPrice));
        Assert.Same(trade, price.List);
        Assert.Equal(104m, price.Entry!.Breaks[0].UnitPrice);
        Assert.Equal("Price from price list TRADE, the price list of customer group TRADE, which applies from 2026-02-14 with no end date.", decisions[0].Reason);
        Assert.Equal("Price list GEN has 119.00, but the customer group's price list takes precedence over the general price list.", decisions[1].Reason);
    }

    [Fact]
    public void A_product_missing_from_the_group_list_falls_back_to_the_general_list()
    {
        var trade = Active(2, "TRADE", Trade, prices: Price(Product(9), 5m));

        var (price, decisions) = Resolve(Context(TradeCustomer, TradeGroup, groupList: trade, generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.Equal((PricingRule.GeneralPriceList, 119m), (price.Source, price.UnitPrice));
        Assert.Equal("Price list TRADE, the price list of customer group TRADE, has no price for TL-DRILL.", decisions[0].Reason);
        Assert.False(decisions[0].Applied);
    }

    [Fact]
    public void A_group_without_a_list_in_force_is_mentioned()
    {
        var (_, decisions) = Resolve(Context(TradeCustomer, TradeGroup, generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        var group = decisions[0];
        Assert.Equal((PricingRule.GroupPriceList, Trade, "TRADE", false), (group.Rule, group.RuleId, group.Reference, group.Applied));
        Assert.Equal("No price list for customer group TRADE is in force on 2026-03-16.", group.Reason);
    }

    [Fact]
    public void The_base_price_is_the_last_resort()
    {
        var (price, decisions) = Resolve(Context(generalList: Active(1, "GEN", prices: Price(Product(9), 5m))));

        Assert.Equal((PricingRule.BasePrice, 129m), (price.Source, price.UnitPrice));
        Assert.Null(price.Entry);
        var basePrice = decisions[^1];
        Assert.True(basePrice.Applied);
        Assert.Equal((Drill.Id, "TL-DRILL", 129m), (basePrice.RuleId, basePrice.Reference, basePrice.UnitPrice));
        Assert.Equal("No customer price or price list has a price for this product, so its base price applies.", basePrice.Reason);
    }

    [Fact]
    public void Without_a_customer_only_the_general_list_and_base_price_are_looked_at()
    {
        var (price, decisions) = Resolve(Context(generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.Equal(119m, price.UnitPrice);
        Assert.Equal([PricingRule.GeneralPriceList, PricingRule.BasePrice], decisions.Select(d => d.Rule));
        Assert.Equal("The base price of 129.00 is only used when nothing else has a price; the general price list takes precedence.", decisions[1].Reason);
    }

    [Fact]
    public void A_customer_without_a_group_skips_the_group_step()
    {
        var customer = Customer(3);

        var (_, decisions) = Resolve(Context(customer, generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.DoesNotContain(decisions, d => d.Rule == PricingRule.GroupPriceList);
    }

    [Fact]
    public void Applied_decisions_carry_the_unit_price_and_skipped_ones_do_not()
    {
        var (_, decisions) = Resolve(Context(generalList: Active(1, "GEN", prices: Price(Drill, 119m))));

        Assert.Equal(119m, decisions[0].UnitPrice);
        Assert.Null(decisions[1].UnitPrice);
    }
}
