using PriceRule.Domain.Pricing;
using PriceRule.Domain.Promotions;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class PromotionSelectorTests
{
    private static readonly PriceRule.Domain.Catalogue.Product Gloves = Product(8, 7.2m, Safety, "SF-GLOVES");
    private static readonly ListPrice FromList = new(PricingRule.GeneralPriceList, 10m, null, null);

    private static (decimal Net, List<RuleDecision> Decisions) Apply(
        decimal unitPrice,
        IReadOnlyList<Promotion> promotions,
        int quantity = 1,
        PriceRule.Domain.Customers.Customer? customer = null,
        ListPrice? listPrice = null)
    {
        var decisions = new List<RuleDecision>();
        var net = PromotionSelector.Apply(Context(customer, promotions: promotions), Gloves, quantity, listPrice ?? FromList, unitPrice, decisions);
        return (net, decisions);
    }

    private static Promotion Percent(int id, decimal value, bool exclusive = false, int? groupId = null, int minQuantity = 1) =>
        Published(id, $"PCT-{id}", Terms(DiscountType.Percentage, value, exclusive: exclusive, groupId: groupId, minQuantity: minQuantity));

    private static Promotion Amount(int id, decimal value, bool exclusive = false) =>
        Published(id, $"AMT-{id}", Terms(DiscountType.FixedAmount, value, exclusive: exclusive));

    [Fact]
    public void No_promotion_leaves_the_price_alone()
    {
        var (net, decisions) = Apply(10m, []);

        Assert.Equal(10m, net);
        Assert.Empty(decisions);
    }

    [Fact]
    public void Promotions_for_other_products_are_not_mentioned()
    {
        var elsewhere = Published(1, "TOOLS", Terms(target: PromotionTarget.Category, categoryId: Tools));

        var (net, decisions) = Apply(10m, [elsewhere]);

        Assert.Equal(10m, net);
        Assert.Empty(decisions);
    }

    [Fact]
    public void Combinable_promotions_stack_percentages_first_then_fixed_amounts()
    {
        var (net, decisions) = Apply(10m, [Amount(1, 1m), Percent(2, 10m), Percent(3, 20m)]);

        // 10.00 less 20% is 8.00, less 10% is 7.20, less 1.00 is 6.20.
        Assert.Equal(6.2m, net);
        Assert.Equal(["PCT-3", "PCT-2", "AMT-1"], decisions.Select(d => d.Reference));
        Assert.Equal([8m, 7.2m, 6.2m], decisions.Select(d => d.UnitPrice!.Value));
        Assert.Equal("Promotion PCT-2: 10% off, all products, 2026-03-15 to 2026-03-26. Combinable with other promotions: 0.80 off 8.00.", decisions[1].Reason);
    }

    [Fact]
    public void An_exclusive_promotion_wins_when_it_gives_more_than_the_combinable_ones_together()
    {
        var (net, decisions) = Apply(6.8m, [Amount(1, 0.5m), Percent(2, 15m, exclusive: true)]);

        Assert.Equal(5.78m, net);
        var applied = Assert.Single(decisions, d => d.Applied);
        Assert.Equal("PCT-2", applied.Reference);
        Assert.Equal("Promotion PCT-2: 15% off, all products, 2026-03-15 to 2026-03-26. Exclusive, so it applies on its own: 1.02 off 6.80.", applied.Reason);
        Assert.Equal(
            "Exclusive promotion PCT-2 takes 1.02 off each unit, more than the 0.50 the combinable promotions give together, and cannot be combined with them.",
            decisions.Single(d => d.Reference == "AMT-1").Reason);
    }

    [Fact]
    public void Combinable_promotions_win_when_they_give_more_together()
    {
        var (net, decisions) = Apply(100m, [Percent(1, 10m), Amount(2, 5m, exclusive: true)]);

        Assert.Equal(90m, net);
        Assert.Equal(
            "Exclusive promotion AMT-2 would take 5.00 off each unit; the combinable promotions take 10.00 together, at least as much, so they are used instead.",
            decisions.Single(d => d.Reference == "AMT-2").Reason);
    }

    [Fact]
    public void On_a_tie_the_combinable_promotions_are_kept()
    {
        var (net, decisions) = Apply(50m, [Percent(1, 10m), Amount(2, 5m, exclusive: true)]);

        Assert.Equal(45m, net);
        Assert.Equal("PCT-1", Assert.Single(decisions, d => d.Applied).Reference);
    }

    [Fact]
    public void Of_several_exclusive_promotions_the_largest_discount_wins()
    {
        var (net, decisions) = Apply(20m, [Percent(1, 10m, exclusive: true), Amount(2, 3m, exclusive: true)]);

        Assert.Equal(17m, net);
        Assert.Equal("AMT-2", Assert.Single(decisions, d => d.Applied).Reference);
        Assert.Equal("Only one exclusive promotion applies; AMT-2 takes 3.00 off each unit against 2.00 for this one.", decisions.Single(d => d.Reference == "PCT-1").Reason);
    }

    [Fact]
    public void Of_two_equal_exclusive_promotions_the_older_wins()
    {
        var (_, decisions) = Apply(20m, [Amount(5, 2m, exclusive: true), Percent(3, 10m, exclusive: true)]);

        Assert.Equal("PCT-3", Assert.Single(decisions, d => d.Applied).Reference);
        Assert.Equal("Only one exclusive promotion applies; PCT-3 takes as much off and was set up first.", decisions.Single(d => d.Reference == "AMT-5").Reason);
    }

    [Fact]
    public void A_group_promotion_is_skipped_for_other_customers()
    {
        var (net, decisions) = Apply(10m, [Percent(1, 10m, groupId: Trade)], customer: Customer(1, Wholesale));

        Assert.Equal(10m, net);
        Assert.Equal("Promotion PCT-1 is only for customer group TRADE.", Assert.Single(decisions).Reason);
    }

    [Fact]
    public void A_group_promotion_applies_to_customers_in_the_group()
    {
        var (net, _) = Apply(10m, [Percent(1, 10m, groupId: Trade)], customer: Customer(1, Trade));

        Assert.Equal(9m, net);
    }

    [Fact]
    public void A_minimum_quantity_must_be_reached_on_the_line()
    {
        var bulk = Percent(1, 8m, minQuantity: 200);

        Assert.Equal("Promotion PCT-1 needs at least 200 units on the line; this line has 199.", Assert.Single(Apply(10m, [bulk], 199).Decisions).Reason);
        Assert.Equal(9.2m, Apply(10m, [bulk], 200).Net);
    }

    [Fact]
    public void A_promotion_outside_its_dates_drafts_and_cancelled_ones_are_explained()
    {
        var future = Published(1, "FUTURE", Terms(starts: 5, ends: 10));
        var draft = Draft(2, "DRAFT", Terms());
        var cancelled = Published(3, "GONE", Terms());
        cancelled.Cancel("user1", null, Now);

        var (net, decisions) = Apply(10m, [future, draft, cancelled]);

        Assert.Equal(10m, net);
        Assert.Equal(
            [
                "Promotion FUTURE runs from 2026-03-21 to 2026-03-26, not on 2026-03-16.",
                "Promotion DRAFT is a draft and has not been published.",
                "Promotion GONE was cancelled.",
            ],
            decisions.Select(d => d.Reason));
    }

    [Fact]
    public void Customer_prices_are_net_so_no_promotion_applies()
    {
        var customerPrice = new ListPrice(PricingRule.CustomerPrice, 9m, null, null);

        var (net, decisions) = Apply(9m, [Percent(1, 50m)], listPrice: customerPrice);

        Assert.Equal(9m, net);
        Assert.Equal("The line is priced at the customer's agreed price, which is net, so promotions do not apply.", Assert.Single(decisions).Reason);
    }

    [Fact]
    public void Stacking_stops_at_zero()
    {
        var (net, decisions) = Apply(3m, [Amount(1, 2m), Amount(2, 2m), Amount(3, 2m)]);

        Assert.Equal(0m, net);
        Assert.Equal([true, true, false], decisions.Select(d => d.Applied));
        Assert.Equal("The unit price is already 0.00, so there is nothing left to take off.", decisions[2].Reason);
    }

    [Fact]
    public void The_explanation_names_category_group_and_minimum_quantity()
    {
        var promotion = Published(1, "SAFE", Terms(target: PromotionTarget.Category, categoryId: Safety, groupId: Trade, minQuantity: 2));

        var (_, decisions) = Apply(10m, [promotion], quantity: 2, customer: Customer(1, Trade));

        Assert.StartsWith("Promotion SAFE: 10% off, category SAFETY, customer group TRADE only, from 2 units, 2026-03-15 to 2026-03-26.", decisions[0].Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Ineligibility_is_null_for_an_eligible_promotion() =>
        Assert.Null(PromotionSelector.Ineligibility(Percent(1, 10m), Context(), 1));
}
