using PriceRule.Domain.Common;
using PriceRule.Domain.PriceLists;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class PriceListTests
{
    private static readonly PriceRule.Domain.Catalogue.Product Hammer = Product(1, 24m);
    private static readonly PriceRule.Domain.Catalogue.Product Drill = Product(2, 129m);

    [Fact]
    public void A_new_list_is_a_draft_without_prices()
    {
        var list = new PriceList(" gen-2026 ", "General", null, Period(0), Now);

        Assert.Equal("GEN-2026", list.Code);
        Assert.Equal(PriceListStatus.Draft, list.Status);
        Assert.True(list.IsGeneral);
        Assert.Empty(list.Entries);
        Assert.Equal([PriceListStatus.Active, PriceListStatus.Archived], list.AllowedTransitions);
    }

    [Fact]
    public void Setting_a_price_again_replaces_it()
    {
        var list = Draft(1, "GEN", prices: Price(Hammer, 22m, From(10, 20m)));

        list.SetEntry(Hammer.Id, 21m, []);

        var entry = Assert.Single(list.Entries);
        Assert.Equal(21m, entry.UnitPrice);
        Assert.Empty(entry.Breaks);
    }

    [Fact]
    public void An_entry_gives_the_break_price_for_large_quantities()
    {
        var list = Draft(1, "GEN", prices: Price(Hammer, 22m, From(10, 20m), From(50, 18.5m)));
        var entry = list.EntryFor(Hammer.Id)!;

        Assert.Equal((22m, (VolumeBreak?)null), entry.PriceFor(9));
        Assert.Equal((20m, From(10, 20m)), entry.PriceFor(10));
        Assert.Equal((18.5m, From(50, 18.5m)), entry.PriceFor(60));
    }

    [Fact]
    public void A_price_can_be_removed_from_a_draft()
    {
        var list = Draft(1, "GEN", prices: [Price(Hammer, 22m), Price(Drill, 119m)]);

        list.RemoveEntry(Hammer.Id);

        Assert.Equal([Drill.Id], list.Entries.Select(e => e.ProductId));
        Assert.Equal("entry_not_found", CodeOf(() => list.RemoveEntry(Hammer.Id)));
    }

    [Fact]
    public void Only_a_draft_can_be_changed()
    {
        var list = Active(1, "GEN", prices: Price(Hammer, 22m));

        Assert.Equal("price_list_not_draft", CodeOf(() => list.SetEntry(Drill.Id, 119m, [])));
        Assert.Equal("price_list_not_draft", CodeOf(() => list.RemoveEntry(Hammer.Id)));
        Assert.Equal("price_list_not_draft", CodeOf(() => list.Update("Renamed", null, Period(0))));
    }

    [Fact]
    public void Activating_records_who_and_when_and_raises_an_event()
    {
        var list = Draft(1, "TRADE", Trade, 0, 30, Price(Hammer, 20m));

        list.Activate([], Today, "user2", Now);

        Assert.Equal(PriceListStatus.Active, list.Status);
        Assert.Equal(("user2", Now), (list.ActivatedBy, list.ActivatedAt));
        var activated = Assert.IsType<PriceListActivated>(Assert.Single(list.DequeueDomainEvents()));
        Assert.Equal(new PriceListActivated(1, "TRADE", Trade, Today, Day(30), "user2", Now), activated);
    }

    [Fact]
    public void An_empty_list_cannot_be_activated() =>
        Assert.Equal("price_list_empty", CodeOf(() => Draft(1, "GEN").Activate([], Today, "user1", Now)));

    [Fact]
    public void A_list_whose_period_has_passed_cannot_be_activated()
    {
        var list = Draft(1, "GEN", null, -30, -1, Price(Hammer, 22m));

        Assert.Equal("price_list_expired", CodeOf(() => list.Activate([], Today, "user1", Now)));
    }

    [Fact]
    public void A_list_ending_today_can_still_be_activated()
    {
        var list = Draft(1, "GEN", null, -30, 0, Price(Hammer, 22m));

        list.Activate([], Today, "user1", Now);

        Assert.True(list.IsInForceOn(Today));
    }

    [Fact]
    public void Two_active_lists_for_the_same_customers_cannot_overlap()
    {
        var current = Active(1, "GEN-CURRENT", null, -30, null, Price(Hammer, 22m));
        var next = Draft(2, "GEN-NEXT", null, 30, null, Price(Hammer, 23m));

        var exception = Assert.Throws<BusinessRuleException>(() => next.Activate([current], Today, "user1", Now));

        Assert.Equal("price_list_overlap", exception.Code);
        Assert.Equal("Price list GEN-NEXT overlaps active price list GEN-CURRENT, which applies from 2026-02-14 with no end date.", exception.Message);
    }

    [Fact]
    public void Ending_the_current_list_makes_room_for_the_next()
    {
        var current = Active(1, "GEN-CURRENT", null, -30, null, Price(Hammer, 22m));
        var next = Draft(2, "GEN-NEXT", null, 30, null, Price(Hammer, 23m));

        current.EndOn(Day(29), Today);
        next.Activate([current], Today, "user1", Now);

        Assert.True(current.IsInForceOn(Day(29)));
        Assert.False(current.IsInForceOn(Day(30)));
        Assert.True(next.IsInForceOn(Day(30)));
    }

    [Fact]
    public void Lists_for_other_customers_and_lists_no_longer_active_do_not_clash()
    {
        var general = Active(1, "GEN", null, -30, null, Price(Hammer, 22m));
        var wholesale = Active(2, "WHS", Wholesale, -30, null, Price(Hammer, 19m));
        var archived = Active(3, "TRADE-OLD", Trade, -30, null, Price(Hammer, 20m));
        archived.Archive(Now);
        var trade = Draft(4, "TRADE", Trade, 0, null, Price(Hammer, 21m));

        trade.Activate([general, wholesale, archived], Today, "user1", Now);

        Assert.Equal(PriceListStatus.Active, trade.Status);
    }

    [Fact]
    public void An_active_list_cannot_be_activated_again()
    {
        var list = Active(1, "GEN", prices: Price(Hammer, 22m));

        Assert.Throws<InvalidStatusTransitionException>(() => list.Activate([], Today, "user1", Now));
    }

    [Fact]
    public void An_end_can_only_be_brought_forward_and_not_into_the_past()
    {
        var list = Active(1, "GEN", null, -30, 30, Price(Hammer, 22m));

        Assert.Equal("end_not_earlier", CodeOf(() => list.EndOn(Day(30), Today)));
        Assert.Equal("end_in_past", CodeOf(() => list.EndOn(Day(-1), Today)));
        list.EndOn(Today, Today);
        Assert.Equal(Today, list.ValidTo);
    }

    [Fact]
    public void An_end_date_before_the_start_is_rejected()
    {
        var list = Active(1, "GEN", null, 10, null, Price(Hammer, 22m));

        Assert.Equal("invalid_validity", CodeOf(() => list.EndOn(Day(5), Today)));
    }

    [Fact]
    public void Only_an_active_list_can_be_ended() =>
        Assert.Equal("price_list_not_active", CodeOf(() => Draft(1, "GEN", prices: Price(Hammer, 22m)).EndOn(Day(5), Today)));

    [Fact]
    public void Archiving_is_final()
    {
        var list = Active(1, "GEN", prices: Price(Hammer, 22m));

        list.Archive(Now);

        Assert.Equal(PriceListStatus.Archived, list.Status);
        Assert.Equal(Now, list.ArchivedAt);
        Assert.Empty(list.AllowedTransitions);
        Assert.False(list.IsInForceOn(Today));
        Assert.Throws<InvalidStatusTransitionException>(() => list.Archive(Now));
    }

    [Fact]
    public void A_draft_can_be_archived_without_ever_being_used()
    {
        var list = Draft(1, "GEN", prices: Price(Hammer, 22m));

        list.Archive(Now);

        Assert.Null(list.ActivatedAt);
        Assert.Empty(list.DequeueDomainEvents());
    }

    [Fact]
    public void A_draft_is_never_in_force() =>
        Assert.False(Draft(1, "GEN", prices: Price(Hammer, 22m)).IsInForceOn(Today));

    [Fact]
    public void A_copy_is_a_draft_for_the_same_customers_with_the_same_prices()
    {
        var source = Active(1, "TRADE", Trade, -30, null, [Price(Hammer, 20m, From(10, 18m)), Price(Drill, 110m)]);

        var copy = source.CopyAs("trade-next", "Trade, next", Period(60), Now);

        Assert.Equal(("TRADE-NEXT", PriceListStatus.Draft, Trade), (copy.Code, copy.Status, copy.CustomerGroupId));
        Assert.Equal(Day(60), copy.ValidFrom);
        Assert.Equal(source.Entries.Select(e => (e.ProductId, e.UnitPrice)), copy.Entries.Select(e => (e.ProductId, e.UnitPrice)));
        Assert.Equal([From(10, 18m)], copy.EntryFor(Hammer.Id)!.Breaks);

        copy.SetEntry(Hammer.Id, 21m, []);
        Assert.Equal(20m, source.EntryFor(Hammer.Id)!.UnitPrice);
    }

    [Fact]
    public void A_draft_can_move_to_another_group_and_period()
    {
        var list = Draft(1, "LIST", Trade, prices: Price(Hammer, 20m));

        list.Update("Wholesale list", Wholesale, Period(10, 20));

        Assert.Equal((Wholesale, Day(10), Day(20)), (list.CustomerGroupId, list.ValidFrom, list.ValidTo));
        Assert.False(list.IsGeneral);
    }
}
