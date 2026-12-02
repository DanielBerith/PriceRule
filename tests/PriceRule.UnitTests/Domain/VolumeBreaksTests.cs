using PriceRule.Domain.Common;
using PriceRule.Domain.PriceLists;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class VolumeBreaksTests
{
    [Fact]
    public void Breaks_are_returned_ordered_by_quantity()
    {
        var breaks = VolumeBreaks.Validate(10m, [From(50, 8m), From(10, 9m)]);

        Assert.Equal([From(10, 9m), From(50, 8m)], breaks);
    }

    [Fact]
    public void No_breaks_is_fine() => Assert.Empty(VolumeBreaks.Validate(10m, []));

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(100_001)]
    public void A_break_starts_between_2_and_the_maximum_quantity(int quantity) =>
        Assert.Equal("invalid_break_quantity", CodeOf(() => VolumeBreaks.Validate(10m, [From(quantity, 9m)])));

    [Fact]
    public void Two_breaks_cannot_start_at_the_same_quantity()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => VolumeBreaks.Validate(10m, [From(10, 9m), From(10, 8m)]));

        Assert.Equal("duplicate_break", exception.Code);
        Assert.Equal("There is more than one volume break from 10 units.", exception.Message);
    }

    [Fact]
    public void Each_break_is_cheaper_than_the_price_for_fewer_units()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => VolumeBreaks.Validate(10m, [From(10, 9m), From(50, 9m)]));

        Assert.Equal("break_price_not_lower", exception.Code);
        Assert.Equal("The price from 50 units (9.00) must be lower than the price for fewer units (9.00).", exception.Message);
    }

    [Fact]
    public void The_first_break_is_cheaper_than_the_unit_price() =>
        Assert.Equal("break_price_not_lower", CodeOf(() => VolumeBreaks.Validate(10m, [From(10, 10m)])));

    [Fact]
    public void A_break_price_is_a_valid_price() =>
        Assert.Equal("invalid_price", CodeOf(() => VolumeBreaks.Validate(10m, [From(10, 9.999m)])));

    [Fact]
    public void A_price_has_at_most_ten_breaks()
    {
        var breaks = Enumerable.Range(0, 11).Select(i => From(10 + i, 9.9m - (i * 0.1m)));

        Assert.Equal("too_many_breaks", CodeOf(() => VolumeBreaks.Validate(10m, breaks)));
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(9, null)]
    [InlineData(10, 10)]
    [InlineData(49, 10)]
    [InlineData(50, 50)]
    [InlineData(1000, 50)]
    public void The_break_reached_by_the_quantity_applies(int quantity, int? expected)
    {
        IReadOnlyList<VolumeBreak> breaks = [From(10, 9m), From(50, 8m)];

        Assert.Equal(expected, VolumeBreaks.For(breaks, quantity)?.MinQuantity);
    }
}
