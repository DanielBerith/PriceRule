namespace PriceRule.Domain.Promotions;

/// <summary>The promotions a scheduler run started and ended.</summary>
public sealed record ScheduleChanges(IReadOnlyList<Promotion> Started, IReadOnlyList<Promotion> Ended);

/// <summary>
/// Brings promotion statuses up to date with the calendar: scheduled promotions whose first day has come start
/// running, and running promotions whose last day has passed end. A promotion missed for its whole range starts
/// and ends in the same run, so both events are still raised.
/// </summary>
public static class PromotionScheduler
{
    public static ScheduleChanges Run(IEnumerable<Promotion> promotions, DateOnly today, DateTimeOffset now)
    {
        var started = new List<Promotion>();
        var ended = new List<Promotion>();
        foreach (var promotion in promotions.OrderBy(p => p.StartsOn).ThenBy(p => p.Id))
        {
            if (promotion.Status == PromotionStatus.Scheduled && promotion.StartsOn <= today)
            {
                promotion.Start(today, now);
                started.Add(promotion);
            }

            if (promotion.Status == PromotionStatus.Running && promotion.EndsOn < today)
            {
                promotion.End(today, now);
                ended.Add(promotion);
            }
        }

        return new ScheduleChanges(started, ended);
    }
}
