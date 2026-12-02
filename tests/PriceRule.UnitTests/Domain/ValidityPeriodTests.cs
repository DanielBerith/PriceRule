using PriceRule.Domain.Common;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class ValidityPeriodTests
{
    [Fact]
    public void The_end_cannot_be_before_the_start() =>
        Assert.Equal("invalid_validity", CodeOf(() => _ = new ValidityPeriod(Day(5), Day(4))));

    [Fact]
    public void A_one_day_period_starts_and_ends_on_the_same_day()
    {
        var period = new ValidityPeriod(Today, Today);

        Assert.True(period.Contains(Today));
        Assert.False(period.Contains(Day(1)));
        Assert.False(period.Contains(Day(-1)));
    }

    [Fact]
    public void Both_ends_are_included()
    {
        var period = Period(0, 10);

        Assert.True(period.Contains(Day(0)));
        Assert.True(period.Contains(Day(10)));
        Assert.False(period.Contains(Day(11)));
    }

    [Fact]
    public void A_period_without_an_end_runs_on_indefinitely()
    {
        var period = Period(0);

        Assert.True(period.Contains(Day(5000)));
        Assert.False(period.Contains(Day(-1)));
    }

    [Theory]
    [InlineData(0, 10, 10, 20, true)]
    [InlineData(0, 10, 11, 20, false)]
    [InlineData(5, 6, 0, 10, true)]
    [InlineData(11, 20, 0, 10, false)]
    public void Periods_overlap_when_they_share_a_day(int from1, int to1, int from2, int to2, bool overlaps)
    {
        Assert.Equal(overlaps, Period(from1, to1).Overlaps(Period(from2, to2)));
        Assert.Equal(overlaps, Period(from2, to2).Overlaps(Period(from1, to1)));
    }

    [Fact]
    public void Open_ended_periods_overlap_everything_after_their_start()
    {
        Assert.True(Period(0).Overlaps(Period(1000, 1001)));
        Assert.True(Period(0).Overlaps(Period(-10)));
        Assert.False(Period(0).Overlaps(Period(-10, -1)));
    }

    [Fact]
    public void A_period_has_ended_only_after_its_last_day()
    {
        Assert.False(Period(-10, 0).HasEndedBefore(Today));
        Assert.True(Period(-10, -1).HasEndedBefore(Today));
        Assert.False(Period(-10).HasEndedBefore(Today));
    }

    [Fact]
    public void Describes_itself_for_messages()
    {
        Assert.Equal("from 2026-03-16 to 2026-03-31", Period(0, 15).ToString());
        Assert.Equal("from 2026-03-16 with no end date", Period(0).ToString());
    }
}
