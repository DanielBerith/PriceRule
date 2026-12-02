import { describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { PromotionScheduler } from "../../../src/domain/promotions/promotion-scheduler.js";
import { Promotion, type PromotionTarget } from "../../../src/domain/promotions/promotion.js";
import { codeOf, day, draftPromotion, Now, published, ruleError, Safety, terms, Today, Tools, Trade, Wholesale } from "../support/test-data.js";

const later = (days: number) => new Date(Now.getTime() + days * 86_400_000);

describe("promotion terms", () => {
  it("start a draft", () => {
    const promotion = Promotion.create(" spring-10 ", terms(), Now);
    expect(promotion.code).toBe("SPRING-10");
    expect(promotion.status).toBe("Draft");
    expect(promotion.allowedTransitions).toEqual(["Scheduled", "Running", "Cancelled"]);
  });

  it.each([0, 100.01, 10.001])("refuse a percentage of %s", (value) => {
    const error = ruleError(() => Promotion.create("P", terms({ value }), Now));
    expect(error.code).toBe("invalid_percentage");
    expect(error.message).toBe("A percentage must be more than 0 and at most 100, with at most 2 decimals.");
  });

  it("make a product free at 100%", () => {
    const promotion = Promotion.create("P", terms({ value: 100 }), Now);
    expect(12.34 - promotion.discountOn(12.34)).toBe(0);
  });

  it("need a valid fixed amount", () => {
    expect(codeOf(() => Promotion.create("P", terms({ discountType: "FixedAmount", value: 0 }), Now))).toBe("invalid_price");
  });

  it("cannot end before they start", () => {
    expect(codeOf(() => Promotion.create("P", terms({ starts: 5, ends: 4 }), Now))).toBe("invalid_validity");
  });

  it("run for at most 366 days", () => {
    expect(Promotion.create("P", terms({ starts: 0, ends: 365 }), Now).endsOn).toBe(day(365));
    const error = ruleError(() => Promotion.create("P", terms({ starts: 0, ends: 366 }), Now));
    expect(error.code).toBe("promotion_too_long");
    expect(error.message).toBe("A promotion can run for at most 366 days.");
  });

  it.each<[PromotionTarget, number | null, boolean, string]>([
    ["AllProducts", 1, false, "A promotion on all products cannot name a category or products."],
    ["AllProducts", null, true, "A promotion on all products cannot name a category or products."],
    ["Category", null, false, "A promotion on a category names the category and no products."],
    ["Category", 1, true, "A promotion on a category names the category and no products."],
    ["Products", null, false, "A promotion on products names between 1 and 100 products and no category."],
    ["Products", 1, true, "A promotion on products names between 1 and 100 products and no category."],
  ])("match the target %s to what is named (%#)", (target, categoryId, withProducts, message) => {
    const error = ruleError(() => Promotion.create("P", terms({ target, categoryId, productIds: withProducts ? [1] : [] }), Now));
    expect(error.code).toBe("invalid_target");
    expect(error.message).toBe(message);
  });

  it("name a product only once", () => {
    const error = ruleError(() => Promotion.create("P", terms({ target: "Products", productIds: [1, 1] }), Now));
    expect(error.message).toBe("A product can only be named once.");
  });

  it("name at most 100 products", () => {
    const productIds = Array.from({ length: 101 }, (_, i) => i + 1);
    expect(codeOf(() => Promotion.create("P", terms({ target: "Products", productIds }), Now))).toBe("invalid_target");
  });

  it("keep the products in order", () => {
    const promotion = Promotion.create("P", terms({ target: "Products", productIds: [9, 2, 5] }), Now);
    expect(promotion.terms.productIds).toEqual([2, 5, 9]);
  });

  it("need a minimum quantity between 1 and 10000", () => {
    expect(codeOf(() => Promotion.create("P", terms({ minQuantity: 0 }), Now))).toBe("out_of_range");
    expect(codeOf(() => Promotion.create("P", terms({ minQuantity: 10_001 }), Now))).toBe("out_of_range");
  });

  it("can change while a draft", () => {
    const promotion = draftPromotion(1, "P", terms());
    promotion.update(terms({ discountType: "FixedAmount", value: 2.5, isExclusive: true, customerGroupId: Trade, minQuantity: 3 }));
    expect([promotion.discountType, promotion.value, promotion.isExclusive, promotion.customerGroupId, promotion.minQuantity]).toEqual([
      "FixedAmount",
      2.5,
      true,
      Trade,
      3,
    ]);
  });

  it("are fixed once published", () => {
    const promotion = published(1, "P", terms());
    const error = ruleError(() => promotion.update(terms({ value: 20 })));
    expect(error.code).toBe("promotion_not_draft");
    expect(error.message).toBe("Promotion P is Running; only a draft can be changed.");
  });
});

describe("the life of a promotion", () => {
  it("runs at once when activated on or after its first day", () => {
    const promotion = draftPromotion(1, "P", terms({ starts: 0, ends: 10 }));
    promotion.activate(Today, "user2", Now);
    expect(promotion.status).toBe("Running");
    expect([promotion.state.activatedBy, promotion.state.activatedAt, promotion.state.startedAt]).toEqual(["user2", Now, Now]);
    expect(promotion.dequeueEvents()).toEqual([{ type: "PromotionStarted", occurredAt: Now, promotionId: 1, code: "P", startsOn: Today, endsOn: day(10) }]);
  });

  it("is scheduled without an event when activated before its first day", () => {
    const promotion = draftPromotion(1, "P", terms({ starts: 5, ends: 10 }));
    promotion.activate(Today, "user2", Now);
    expect(promotion.status).toBe("Scheduled");
    expect(promotion.state.startedAt).toBeNull();
    expect(promotion.dequeueEvents()).toEqual([]);
  });

  it("cannot be activated after its last day", () => {
    const error = ruleError(() => draftPromotion(1, "P", terms({ starts: -10, ends: -1 })).activate(Today, "user1", Now));
    expect(error.code).toBe("promotion_expired");
    expect(error.message).toBe("Promotion P ended on 2026-03-15 and cannot be activated.");
  });

  it("starts on its first day when scheduled", () => {
    const promotion = published(1, "P", terms({ starts: 5, ends: 10 }));
    const error = ruleError(() => promotion.start(day(4), Now));
    expect(error.code).toBe("promotion_not_due");
    expect(error.message).toBe("Promotion P starts on 2026-03-21.");
    promotion.start(day(5), later(5));
    expect(promotion.status).toBe("Running");
    expect(promotion.dequeueEvents().map((e) => e.type)).toEqual(["PromotionStarted"]);
  });

  it("ends after its last day", () => {
    const promotion = published(1, "P", terms({ starts: -5, ends: 0 }));
    const error = ruleError(() => promotion.end(Today, Now));
    expect(error.code).toBe("promotion_still_running");
    expect(error.message).toBe("Promotion P runs until 2026-03-16.");
    promotion.end(day(1), later(1));
    expect(promotion.status).toBe("Ended");
    expect(promotion.dequeueEvents()).toEqual([{ type: "PromotionEnded", occurredAt: later(1), promotionId: 1, code: "P", endsOn: Today, wasCancelled: false }]);
    expect(promotion.allowedTransitions).toEqual([]);
  });

  it("says so when cancelled while running", () => {
    const promotion = published(1, "P", terms({ starts: -5, ends: 5 }));
    promotion.cancel("user3", "Stock sold out", Now);
    expect(promotion.status).toBe("Cancelled");
    expect([promotion.state.cancelledBy, promotion.state.cancellationReason, promotion.state.endedAt]).toEqual(["user3", "Stock sold out", Now]);
    expect(promotion.dequeueEvents()).toMatchObject([{ type: "PromotionEnded", wasCancelled: true }]);
  });

  it("raises nothing when cancelled before it ran", () => {
    const promotion = published(1, "P", terms({ starts: 5, ends: 10 }));
    promotion.cancel("user3", "  ", Now);
    expect(promotion.state.cancellationReason).toBeNull();
    expect(promotion.state.endedAt).toBeNull();
    expect(promotion.dequeueEvents()).toEqual([]);
  });

  it("cannot be cancelled once ended", () => {
    const promotion = published(1, "P", terms({ starts: -5, ends: -1 }));
    promotion.end(Today, Now);
    expect(() => promotion.cancel("user3", null, Now)).toThrow(InvalidStatusTransitionError);
  });
});

describe("what a promotion applies to", () => {
  it("applies within its dates once published and not cancelled", () => {
    const draft = draftPromotion(1, "P", terms({ starts: -1, ends: 1 }));
    const running = published(2, "R", terms({ starts: -1, ends: 1 }));
    const cancelled = published(3, "C", terms({ starts: -1, ends: 1 }));
    cancelled.cancel("user1", null, Now);
    expect(draft.appliesOn(Today)).toBe(false);
    expect(running.appliesOn(day(-1))).toBe(true);
    expect(running.appliesOn(day(1))).toBe(true);
    expect(running.appliesOn(day(2))).toBe(false);
    expect(cancelled.appliesOn(Today)).toBe(false);
  });

  it("applies on its dates while still scheduled, before the job has started it", () => {
    const scheduled = published(1, "P", terms({ starts: 5, ends: 10 }));
    expect(scheduled.status).toBe("Scheduled");
    expect(scheduled.appliesOn(day(5))).toBe(true);
    expect(scheduled.appliesOn(Today)).toBe(false);
  });

  it("targets all products, a category or chosen products", () => {
    const all = draftPromotion(1, "A", terms());
    const category = draftPromotion(2, "C", terms({ target: "Category", categoryId: Tools }));
    const products = draftPromotion(3, "P", terms({ target: "Products", productIds: [7] }));
    expect(all.targets(99, Safety)).toBe(true);
    expect(category.targets(99, Tools)).toBe(true);
    expect(category.targets(99, Safety)).toBe(false);
    expect(products.targets(7, Safety)).toBe(true);
    expect(products.targets(8, Tools)).toBe(false);
  });

  it("is only for its customer group when it has one", () => {
    const open = draftPromotion(1, "A", terms());
    const trade = draftPromotion(2, "T", terms({ customerGroupId: Trade }));
    expect(open.isFor(null)).toBe(true);
    expect(trade.isFor(Trade)).toBe(true);
    expect(trade.isFor(Wholesale)).toBe(false);
    expect(trade.isFor(null)).toBe(false);
  });

  it.each<["Percentage" | "FixedAmount", number, number, number]>([
    ["Percentage", 15, 6.8, 1.02],
    ["Percentage", 8, 4.6, 0.37],
    ["FixedAmount", 5, 30, 5],
    ["FixedAmount", 5, 3, 3],
  ])("gives a discount rounded to cents and never more than the price (%s %s on %s)", (discountType, value, price, expected) => {
    expect(draftPromotion(1, "P", terms({ discountType, value })).discountOn(price)).toBe(expected);
  });

  it("describes the discount", () => {
    expect(draftPromotion(1, "P", terms({ value: 12.5 })).describe()).toBe("12.5% off");
    expect(draftPromotion(1, "P", terms({ discountType: "FixedAmount", value: 2 })).describe()).toBe("2.00 off each unit");
  });
});

describe("the promotion scheduler", () => {
  it("starts scheduled promotions whose first day has come", () => {
    const due = published(1, "DUE", terms({ starts: 3, ends: 10 }));
    const notYet = published(2, "LATER", terms({ starts: 4, ends: 10 }));
    const changes = PromotionScheduler.run([due, notYet], day(3), later(3));
    expect(changes.started).toEqual([due]);
    expect(changes.ended).toEqual([]);
    expect([due.status, notYet.status]).toEqual(["Running", "Scheduled"]);
  });

  it("ends running promotions whose last day has passed", () => {
    const lastDayToday = published(1, "TODAY", terms({ starts: -5, ends: 0 }));
    const finished = published(2, "DONE", terms({ starts: -5, ends: -1 }));
    const changes = PromotionScheduler.run([lastDayToday, finished], Today, Now);
    expect(changes.ended).toEqual([finished]);
    expect(lastDayToday.status).toBe("Running");
    expect(finished.dequeueEvents().map((e) => e.type)).toEqual(["PromotionEnded"]);
  });

  it("starts and ends a promotion missed for its whole range in one run", () => {
    const missed = published(1, "MISSED", terms({ starts: 2, ends: 4 }));
    const changes = PromotionScheduler.run([missed], day(6), later(6));
    expect(changes.started).toEqual([missed]);
    expect(changes.ended).toEqual([missed]);
    expect(missed.dequeueEvents().map((e) => e.type)).toEqual(["PromotionStarted", "PromotionEnded"]);
  });

  it("leaves drafts and cancelled promotions alone", () => {
    const draft = draftPromotion(1, "DRAFT", terms({ starts: -5, ends: -1 }));
    const cancelled = published(2, "CANCELLED", terms({ starts: 5, ends: 10 }));
    cancelled.cancel("user1", null, Now);
    const changes = PromotionScheduler.run([draft, cancelled], day(20), later(20));
    expect(changes).toEqual({ started: [], ended: [] });
    expect(draft.status).toBe("Draft");
  });

  it("changes nothing on a second run the same day", () => {
    const promotion = published(1, "P", terms({ starts: 1, ends: 10 }));
    PromotionScheduler.run([promotion], day(1), later(1));
    promotion.clearEvents();
    expect(PromotionScheduler.run([promotion], day(1), later(1)).started).toEqual([]);
    expect(promotion.dequeueEvents()).toEqual([]);
  });

  it("handles promotions in order of their first day", () => {
    const second = published(1, "SECOND", terms({ starts: 2, ends: 10 }));
    const first = published(2, "FIRST", terms({ starts: 1, ends: 10 }));
    const changes = PromotionScheduler.run([second, first], day(3), later(3));
    expect(changes.started.map((p) => p.code)).toEqual(["FIRST", "SECOND"]);
    expect(addDays(first.startsOn, 1)).toBe(second.startsOn);
  });
});
