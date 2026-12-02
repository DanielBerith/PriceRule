import { describe, expect, it } from "vitest";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { PriceList } from "../../../src/domain/price-lists/price-list.js";
import { activeList, codeOf, day, draftList, from, Now, period, product, ruleError, Today, Trade, Wholesale } from "../support/test-data.js";

const hammer = product(1, 24);
const drill = product(2, 129);

describe("a price list", () => {
  it("starts as a draft without prices", () => {
    const list = PriceList.create(" gen-2026 ", "General", null, period(0), Now);
    expect(list.code).toBe("GEN-2026");
    expect(list.status).toBe("Draft");
    expect(list.isGeneral).toBe(true);
    expect(list.entries).toEqual([]);
    expect(list.allowedTransitions).toEqual(["Active", "Archived"]);
  });

  it("replaces a price that is set again", () => {
    const list = draftList(1, "GEN", { prices: [[hammer, 22, [from(10, 20)]]] });
    list.setEntry(hammer.id, 21, []);
    expect(list.entries).toHaveLength(1);
    expect(list.entries[0]?.unitPrice).toBe(21);
    expect(list.entries[0]?.breaks).toEqual([]);
  });

  it("gives the break price for large quantities", () => {
    const list = draftList(1, "GEN", { prices: [[hammer, 22, [from(10, 20), from(50, 18.5)]]] });
    const entry = list.entryFor(hammer.id)!;
    expect(entry.priceFor(9)).toEqual({ unitPrice: 22, applied: null });
    expect(entry.priceFor(10)).toEqual({ unitPrice: 20, applied: from(10, 20) });
    expect(entry.priceFor(60)).toEqual({ unitPrice: 18.5, applied: from(50, 18.5) });
  });

  it("can lose a price while a draft", () => {
    const list = draftList(1, "GEN", {
      prices: [
        [hammer, 22],
        [drill, 119],
      ],
    });
    list.removeEntry(hammer.id);
    expect(list.entries.map((e) => e.productId)).toEqual([drill.id]);
    const error = ruleError(() => list.removeEntry(hammer.id));
    expect(error.code).toBe("entry_not_found");
    expect(error.message).toBe("Price list GEN has no price for product 1.");
  });

  it("holds at most 500 prices", () => {
    const list = draftList(1, "GEN");
    for (let id = 1; id <= PriceList.MaxEntries; id++) {
      list.setEntry(id, 10, []);
    }
    expect(codeOf(() => list.setEntry(PriceList.MaxEntries + 1, 10, []))).toBe("too_many_entries");
    list.setEntry(1, 9, []);
    expect(list.entryFor(1)?.unitPrice).toBe(9);
  });

  it("can only be changed as a draft", () => {
    const list = activeList(1, "GEN", { prices: [[hammer, 22]] });
    const error = ruleError(() => list.setEntry(drill.id, 119, []));
    expect(error.code).toBe("price_list_not_draft");
    expect(error.message).toBe("Price list GEN is Active; only a draft can be changed.");
    expect(codeOf(() => list.removeEntry(hammer.id))).toBe("price_list_not_draft");
    expect(codeOf(() => list.update("Renamed", null, period(0)))).toBe("price_list_not_draft");
  });

  it("can move to another group and period as a draft", () => {
    const list = draftList(1, "LIST", { groupId: Trade, prices: [[hammer, 20]] });
    list.update("Wholesale list", Wholesale, period(10, 20));
    expect([list.customerGroupId, list.validFrom, list.validTo]).toEqual([Wholesale, day(10), day(20)]);
    expect(list.isGeneral).toBe(false);
  });

  it("is never in force as a draft", () => {
    expect(draftList(1, "GEN", { prices: [[hammer, 22]] }).isInForceOn(Today)).toBe(false);
  });
});

describe("activating a price list", () => {
  it("records who and when and raises an event", () => {
    const list = draftList(1, "TRADE", { groupId: Trade, from: 0, to: 30, prices: [[hammer, 20]] });
    list.activate([], Today, "user2", Now);
    expect(list.status).toBe("Active");
    expect([list.activatedBy, list.activatedAt]).toEqual(["user2", Now]);
    expect(list.dequeueEvents()).toEqual([
      { type: "PriceListActivated", occurredAt: Now, priceListId: 1, code: "TRADE", customerGroupId: Trade, validFrom: Today, validTo: day(30), activatedBy: "user2" },
    ]);
  });

  it("needs at least one price", () => {
    const error = ruleError(() => draftList(1, "GEN").activate([], Today, "user1", Now));
    expect(error.code).toBe("price_list_empty");
    expect(error.message).toBe("Price list GEN has no prices and cannot be activated.");
  });

  it("is refused once the period has passed", () => {
    const list = draftList(1, "GEN", { from: -30, to: -1, prices: [[hammer, 22]] });
    const error = ruleError(() => list.activate([], Today, "user1", Now));
    expect(error.code).toBe("price_list_expired");
    expect(error.message).toBe("Price list GEN applies from 2026-02-14 to 2026-03-15 and cannot be activated any more.");
  });

  it("is still possible on the last day", () => {
    const list = draftList(1, "GEN", { from: -30, to: 0, prices: [[hammer, 22]] });
    list.activate([], Today, "user1", Now);
    expect(list.isInForceOn(Today)).toBe(true);
  });

  it("is refused when another active list for the same customers overlaps", () => {
    const current = activeList(1, "GEN-CURRENT", { prices: [[hammer, 22]] });
    const next = draftList(2, "GEN-NEXT", { from: 30, prices: [[hammer, 23]] });
    const error = ruleError(() => next.activate([current], Today, "user1", Now));
    expect(error.code).toBe("price_list_overlap");
    expect(error.message).toBe("Price list GEN-NEXT overlaps active price list GEN-CURRENT, which applies from 2026-02-14 with no end date.");
  });

  it("names the earliest clash", () => {
    const later = activeList(1, "GEN-B", { from: 10, prices: [[hammer, 22]] });
    const earlier = activeList(2, "GEN-A", { from: -30, to: 5, prices: [[hammer, 22]] });
    const list = draftList(3, "GEN-C", { from: 0, prices: [[hammer, 22]] });
    expect(ruleError(() => list.activate([later, earlier], Today, "user1", Now)).message).toContain("active price list GEN-A");
  });

  it("works once the current list ends before the next starts", () => {
    const current = activeList(1, "GEN-CURRENT", { prices: [[hammer, 22]] });
    const next = draftList(2, "GEN-NEXT", { from: 30, prices: [[hammer, 23]] });
    current.endOn(day(29), Today);
    next.activate([current], Today, "user1", Now);
    expect(current.isInForceOn(day(29))).toBe(true);
    expect(current.isInForceOn(day(30))).toBe(false);
    expect(next.isInForceOn(day(30))).toBe(true);
  });

  it("ignores lists for other customers and lists no longer active", () => {
    const general = activeList(1, "GEN", { prices: [[hammer, 22]] });
    const wholesale = activeList(2, "WHS", { groupId: Wholesale, prices: [[hammer, 19]] });
    const archived = activeList(3, "TRADE-OLD", { groupId: Trade, prices: [[hammer, 20]] });
    archived.archive(Now);
    const trade = draftList(4, "TRADE", { groupId: Trade, from: 0, prices: [[hammer, 21]] });
    trade.activate([general, wholesale, archived], Today, "user1", Now);
    expect(trade.status).toBe("Active");
  });

  it("checks two unsaved lists against each other", () => {
    const first = activeList(0, "GEN-A", { prices: [[hammer, 22]] });
    const second = draftList(0, "GEN-B", { from: 0, prices: [[hammer, 22]] });
    expect(codeOf(() => second.activate([first], Today, "user1", Now))).toBe("price_list_overlap");
  });

  it("happens only once", () => {
    const list = activeList(1, "GEN", { prices: [[hammer, 22]] });
    expect(() => list.activate([], Today, "user1", Now)).toThrow(InvalidStatusTransitionError);
  });
});

describe("ending and archiving a price list", () => {
  it("only brings the end forward, and not into the past", () => {
    const list = activeList(1, "GEN", { from: -30, to: 30, prices: [[hammer, 22]] });
    const error = ruleError(() => list.endOn(day(30), Today));
    expect(error.code).toBe("end_not_earlier");
    expect(error.message).toBe("The end date can only be brought forward; it is 2026-04-15.");
    expect(codeOf(() => list.endOn(day(-1), Today))).toBe("end_in_past");
    list.endOn(Today, Today);
    expect(list.validTo).toBe(Today);
  });

  it("refuses an end before the start", () => {
    const list = activeList(1, "GEN", { from: 10, prices: [[hammer, 22]] });
    expect(codeOf(() => list.endOn(day(5), Today))).toBe("invalid_validity");
  });

  it("only ends an active list", () => {
    const error = ruleError(() => draftList(1, "GEN", { prices: [[hammer, 22]] }).endOn(day(5), Today));
    expect(error.code).toBe("price_list_not_active");
    expect(error.message).toBe("Price list GEN is Draft; only an active list can be ended.");
  });

  it("is final once archived", () => {
    const list = activeList(1, "GEN", { prices: [[hammer, 22]] });
    list.archive(Now);
    expect(list.status).toBe("Archived");
    expect(list.archivedAt).toEqual(Now);
    expect(list.allowedTransitions).toEqual([]);
    expect(list.isInForceOn(Today)).toBe(false);
    expect(() => list.archive(Now)).toThrow(InvalidStatusTransitionError);
  });

  it("can archive a draft that was never used", () => {
    const list = draftList(1, "GEN", { prices: [[hammer, 22]] });
    list.archive(Now);
    expect(list.activatedAt).toBeNull();
    expect(list.dequeueEvents()).toEqual([]);
  });
});

describe("copying a price list", () => {
  it("gives a draft for the same customers with the same prices", () => {
    const source = activeList(1, "TRADE", {
      groupId: Trade,
      prices: [
        [hammer, 20, [from(10, 18)]],
        [drill, 110],
      ],
    });
    const copy = source.copyAs("trade-next", "Trade, next", period(60), Now);
    expect([copy.code, copy.status, copy.customerGroupId, copy.validFrom]).toEqual(["TRADE-NEXT", "Draft", Trade, day(60)]);
    expect(copy.entries.map((e) => [e.productId, e.unitPrice])).toEqual(source.entries.map((e) => [e.productId, e.unitPrice]));
    expect(copy.entryFor(hammer.id)?.breaks).toEqual([from(10, 18)]);
    copy.setEntry(hammer.id, 21, []);
    expect(source.entryFor(hammer.id)?.unitPrice).toBe(20);
  });
});
