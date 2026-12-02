using PriceRule.Domain.Common;
using PriceRule.Domain.Promotions;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class PromotionTests
{
    [Fact]
    public void A_new_promotion_is_a_draft()
    {
        var promotion = new Promotion(" spring-10 ", Terms(), Now);

        Assert.Equal("SPRING-10", promotion.Code);
        Assert.Equal(PromotionStatus.Draft, promotion.Status);
        Assert.Equal([PromotionStatus.Scheduled, PromotionStatus.Running, PromotionStatus.Cancelled], promotion.AllowedTransitions);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100.01")]
    [InlineData("10.001")]
    public void A_percentage_is_above_0_and_at_most_100_with_two_decimals(string value) =>
        Assert.Equal("invalid_percentage", CodeOf(() => _ = new Promotion("P", Terms(value: decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)), Now)));

    [Fact]
    public void A_full_percentage_makes_the_product_free()
    {
        var promotion = new Promotion("P", Terms(value: 100m), Now);

        Assert.Equal(0m, 12.34m - promotion.DiscountOn(12.34m));
    }

    [Fact]
    public void A_fixed_amount_is_a_valid_price() =>
        Assert.Equal("invalid_price", CodeOf(() => _ = new Promotion("P", Terms(DiscountType.FixedAmount, 0m), Now)));

    [Fact]
    public void The_end_cannot_be_before_the_start() =>
        Assert.Equal("invalid_validity", CodeOf(() => _ = new Promotion("P", Terms(starts: 5, ends: 4), Now)));

    [Fact]
    public void A_promotion_runs_for_at_most_366_days()
    {
        _ = new Promotion("P", Terms(starts: 0, ends: 365), Now);

        Assert.Equal("promotion_too_long", CodeOf(() => _ = new Promotion("P", Terms(starts: 0, ends: 366), Now)));
    }

    [Theory]
    [InlineData(PromotionTarget.AllProducts, 1, false)]
    [InlineData(PromotionTarget.AllProducts, null, true)]
    [InlineData(PromotionTarget.Category, null, false)]
    [InlineData(PromotionTarget.Category, 1, true)]
    [InlineData(PromotionTarget.Products, null, false)]
    [InlineData(PromotionTarget.Products, 1, true)]
    public void The_target_must_match_what_is_named(PromotionTarget target, int? categoryId, bool withProducts) =>
        Assert.Equal("invalid_target", CodeOf(() => _ = new Promotion("P", Terms(target: target, categoryId: categoryId, productIds: withProducts ? [1] : null), Now)));

    [Fact]
    public void A_product_is_named_once()
    {
        Assert.Equal("invalid_target", CodeOf(() => _ = new Promotion("P", Terms(target: PromotionTarget.Products, productIds: [1, 1]), Now)));
    }

    [Fact]
    public void Products_are_kept_in_order()
    {
        var promotion = new Promotion("P", Terms(target: PromotionTarget.Products, productIds: [9, 2, 5]), Now);

        Assert.Equal([2, 5, 9], promotion.ProductIds);
    }

    [Fact]
    public void The_minimum_quantity_is_between_1_and_10000() =>
        Assert.Equal("out_of_range", CodeOf(() => _ = new Promotion("P", Terms(minQuantity: 0), Now)));

    [Fact]
    public void Activating_on_or_after_the_first_day_starts_it_running()
    {
        var promotion = Draft(1, "P", Terms(starts: 0, ends: 10));

        promotion.Activate(Today, "user2", Now);

        Assert.Equal(PromotionStatus.Running, promotion.Status);
        Assert.Equal(("user2", Now, Now), (promotion.ActivatedBy, promotion.ActivatedAt, promotion.StartedAt));
        Assert.Equal(new PromotionStarted(1, "P", Today, Day(10), Now), Assert.Single(promotion.DequeueDomainEvents()));
    }

    [Fact]
    public void Activating_before_the_first_day_schedules_it_without_an_event()
    {
        var promotion = Draft(1, "P", Terms(starts: 5, ends: 10));

        promotion.Activate(Today, "user2", Now);

        Assert.Equal(PromotionStatus.Scheduled, promotion.Status);
        Assert.Null(promotion.StartedAt);
        Assert.Empty(promotion.DequeueDomainEvents());
    }

    [Fact]
    public void A_promotion_whose_last_day_has_passed_cannot_be_activated() =>
        Assert.Equal("promotion_expired", CodeOf(() => Draft(1, "P", Terms(starts: -10, ends: -1)).Activate(Today, "user1", Now)));

    [Fact]
    public void A_scheduled_promotion_starts_on_its_first_day()
    {
        var promotion = Published(1, "P", Terms(starts: 5, ends: 10));

        Assert.Equal("promotion_not_due", CodeOf(() => promotion.Start(Day(4), Now)));
        promotion.Start(Day(5), Now.AddDays(5));

        Assert.Equal(PromotionStatus.Running, promotion.Status);
        Assert.IsType<PromotionStarted>(Assert.Single(promotion.DequeueDomainEvents()));
    }

    [Fact]
    public void A_running_promotion_ends_after_its_last_day()
    {
        var promotion = Published(1, "P", Terms(starts: -5, ends: 0));

        Assert.Equal("promotion_still_running", CodeOf(() => promotion.End(Today, Now)));
        promotion.End(Day(1), Now.AddDays(1));

        Assert.Equal(PromotionStatus.Ended, promotion.Status);
        Assert.Equal(new PromotionEnded(1, "P", Today, false, Now.AddDays(1)), Assert.Single(promotion.DequeueDomainEvents()));
        Assert.Empty(promotion.AllowedTransitions);
    }

    [Fact]
    public void Cancelling_a_running_promotion_ends_it_and_says_so()
    {
        var promotion = Published(1, "P", Terms(starts: -5, ends: 5));

        promotion.Cancel("user3", "Stock sold out", Now);

        Assert.Equal(PromotionStatus.Cancelled, promotion.Status);
        Assert.Equal(("user3", "Stock sold out", Now), (promotion.CancelledBy, promotion.CancellationReason, promotion.EndedAt));
        Assert.True(Assert.IsType<PromotionEnded>(Assert.Single(promotion.DequeueDomainEvents())).WasCancelled);
    }

    [Fact]
    public void Cancelling_a_promotion_that_never_ran_raises_nothing()
    {
        var promotion = Published(1, "P", Terms(starts: 5, ends: 10));

        promotion.Cancel("user3", null, Now);

        Assert.Null(promotion.CancellationReason);
        Assert.Null(promotion.EndedAt);
        Assert.Empty(promotion.DequeueDomainEvents());
    }

    [Fact]
    public void An_ended_promotion_cannot_be_cancelled()
    {
        var promotion = Published(1, "P", Terms(starts: -5, ends: -1));
        promotion.End(Today, Now);

        Assert.Throws<InvalidStatusTransitionException>(() => promotion.Cancel("user3", null, Now));
    }

    [Fact]
    public void Only_a_draft_can_be_changed()
    {
        var promotion = Published(1, "P", Terms());

        Assert.Equal("promotion_not_draft", CodeOf(() => promotion.Update(Terms(value: 20m))));
    }

    [Fact]
    public void A_draft_takes_new_terms()
    {
        var promotion = Draft(1, "P", Terms());

        promotion.Update(Terms(DiscountType.FixedAmount, 2.5m, exclusive: true, groupId: Trade, minQuantity: 3));

        Assert.Equal((DiscountType.FixedAmount, 2.5m, true, Trade, 3), (promotion.DiscountType, promotion.Value, promotion.IsExclusive, promotion.CustomerGroupId, promotion.MinQuantity));
    }

    [Fact]
    public void A_promotion_applies_within_its_dates_once_published_and_not_cancelled()
    {
        var draft = Draft(1, "P", Terms(starts: -1, ends: 1));
        var running = Published(2, "R", Terms(starts: -1, ends: 1));
        var cancelled = Published(3, "C", Terms(starts: -1, ends: 1));
        cancelled.Cancel("user1", null, Now);

        Assert.False(draft.AppliesOn(Today));
        Assert.True(running.AppliesOn(Day(-1)));
        Assert.True(running.AppliesOn(Day(1)));
        Assert.False(running.AppliesOn(Day(2)));
        Assert.False(cancelled.AppliesOn(Today));
    }

    [Fact]
    public void A_scheduled_promotion_applies_to_quotes_for_its_dates_before_the_job_has_started_it()
    {
        var scheduled = Published(1, "P", Terms(starts: 5, ends: 10));

        Assert.Equal(PromotionStatus.Scheduled, scheduled.Status);
        Assert.True(scheduled.AppliesOn(Day(5)));
        Assert.False(scheduled.AppliesOn(Today));
    }

    [Fact]
    public void A_promotion_targets_all_products_a_category_or_chosen_products()
    {
        var all = Draft(1, "A", Terms());
        var category = Draft(2, "C", Terms(target: PromotionTarget.Category, categoryId: Tools));
        var products = Draft(3, "P", Terms(target: PromotionTarget.Products, productIds: [7]));

        Assert.True(all.Targets(99, Safety));
        Assert.True(category.Targets(99, Tools));
        Assert.False(category.Targets(99, Safety));
        Assert.True(products.Targets(7, Safety));
        Assert.False(products.Targets(8, Tools));
    }

    [Fact]
    public void A_group_promotion_is_only_for_that_group()
    {
        var open = Draft(1, "A", Terms());
        var trade = Draft(2, "T", Terms(groupId: Trade));

        Assert.True(open.IsFor(null));
        Assert.True(trade.IsFor(Trade));
        Assert.False(trade.IsFor(Wholesale));
        Assert.False(trade.IsFor(null));
    }

    [Theory]
    [InlineData(DiscountType.Percentage, "15", "6.80", "1.02")]
    [InlineData(DiscountType.Percentage, "8", "4.60", "0.37")]
    [InlineData(DiscountType.FixedAmount, "5.00", "30.00", "5.00")]
    [InlineData(DiscountType.FixedAmount, "5.00", "3.00", "3.00")]
    public void The_discount_is_rounded_to_cents_and_never_more_than_the_price(DiscountType type, string value, string price, string expected)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var promotion = Draft(1, "P", Terms(type, decimal.Parse(value, culture)));

        Assert.Equal(decimal.Parse(expected, culture), promotion.DiscountOn(decimal.Parse(price, culture)));
    }

    [Fact]
    public void Describes_the_discount()
    {
        Assert.Equal("12.5% off", Draft(1, "P", Terms(value: 12.5m)).Describe());
        Assert.Equal("2.00 off each unit", Draft(1, "P", Terms(DiscountType.FixedAmount, 2m)).Describe());
    }
}
