using PriceRule.Domain.Promotions;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class PromotionSchedulerTests
{
    [Fact]
    public void Starts_scheduled_promotions_whose_first_day_has_come()
    {
        var due = Published(1, "DUE", Terms(starts: 3, ends: 10));
        var later = Published(2, "LATER", Terms(starts: 4, ends: 10));

        var changes = PromotionScheduler.Run([due, later], Day(3), Now.AddDays(3));

        Assert.Equal([due], changes.Started);
        Assert.Empty(changes.Ended);
        Assert.Equal(PromotionStatus.Running, due.Status);
        Assert.Equal(PromotionStatus.Scheduled, later.Status);
    }

    [Fact]
    public void Ends_running_promotions_whose_last_day_has_passed()
    {
        var lastDayToday = Published(1, "TODAY", Terms(starts: -5, ends: 0));
        var finished = Published(2, "DONE", Terms(starts: -5, ends: -1));

        var changes = PromotionScheduler.Run([lastDayToday, finished], Today, Now);

        Assert.Equal([finished], changes.Ended);
        Assert.Equal(PromotionStatus.Running, lastDayToday.Status);
        Assert.IsType<PromotionEnded>(Assert.Single(finished.DequeueDomainEvents()));
    }

    [Fact]
    public void A_promotion_missed_for_its_whole_range_starts_and_ends_in_one_run()
    {
        var missed = Published(1, "MISSED", Terms(starts: 2, ends: 4));

        var changes = PromotionScheduler.Run([missed], Day(6), Now.AddDays(6));

        Assert.Equal([missed], changes.Started);
        Assert.Equal([missed], changes.Ended);
        Assert.Equal([typeof(PromotionStarted), typeof(PromotionEnded)], missed.DequeueDomainEvents().Select(e => e.GetType()));
    }

    [Fact]
    public void Drafts_and_cancelled_promotions_are_left_alone()
    {
        var draft = Draft(1, "DRAFT", Terms(starts: -5, ends: -1));
        var cancelled = Published(2, "CANCELLED", Terms(starts: 5, ends: 10));
        cancelled.Cancel("user1", null, Now);

        var changes = PromotionScheduler.Run([draft, cancelled], Day(20), Now.AddDays(20));

        Assert.Empty(changes.Started);
        Assert.Empty(changes.Ended);
        Assert.Equal(PromotionStatus.Draft, draft.Status);
    }

    [Fact]
    public void A_second_run_on_the_same_day_changes_nothing()
    {
        var promotion = Published(1, "P", Terms(starts: 1, ends: 10));
        PromotionScheduler.Run([promotion], Day(1), Now.AddDays(1));
        promotion.ClearDomainEvents();

        var again = PromotionScheduler.Run([promotion], Day(1), Now.AddDays(1));

        Assert.Empty(again.Started);
        Assert.Empty(promotion.DequeueDomainEvents());
    }

    [Fact]
    public void Promotions_are_handled_in_order_of_their_first_day()
    {
        var second = Published(1, "SECOND", Terms(starts: 2, ends: 10));
        var first = Published(2, "FIRST", Terms(starts: 1, ends: 10));

        var changes = PromotionScheduler.Run([second, first], Day(3), Now.AddDays(3));

        Assert.Equal(["FIRST", "SECOND"], changes.Started.Select(p => p.Code));
    }
}
