import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { SystemActor } from "../../src/application/common/ports.js";
import type { PromotionEnded, PromotionStarted } from "../../src/domain/promotions/promotion-events.js";
import { createPromotionJob } from "../../src/infrastructure/jobs/promotion-job.js";
import { ok, problem } from "./support/client.js";
import { day, promotion, startApp, type PriceApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: PriceApi;

beforeAll(async () => {
  t = await startApp();
  api = t.api;
});

afterAll(async () => {
  await t.close();
});

const dayMs = 86_400_000;

describe("a promotion", () => {
  it("starts as a draft that does not apply", async () => {
    const category = await api.category();
    const draft = await api.createPromotion(promotion({ value: 15, categoryId: category.id, exclusive: true }));
    expect([draft.status, draft.target, draft.isExclusive, draft.appliesToday, draft.description]).toEqual(["Draft", "Category", true, false, "15% off"]);
    expect(draft.allowedTransitions).toEqual(["Scheduled", "Running", "Cancelled"]);
  });

  it("starts at once when activated on its first day, and says so", async () => {
    const draft = await api.createPromotion(promotion({ categoryId: (await api.category()).id }));
    const running = ok(await t.client.as("user4").post(`/api/promotions/${draft.id}/activate`));
    expect([running.status, running.appliesToday, running.activatedBy]).toEqual(["Running", true, "user4"]);
    const started = t.events.received<PromotionStarted>("PromotionStarted").filter((e) => e.promotionId === draft.id);
    expect(started).toMatchObject([{ startsOn: day(0), endsOn: day(30), code: draft.code }]);
  });

  it("is scheduled when activated before its first day", async () => {
    const scheduled = await api.publish(promotion({ categoryId: (await api.category()).id, starts: 5, ends: 10 }));
    expect([scheduled.status, scheduled.startedAt]).toEqual(["Scheduled", null]);
    expect(t.events.received<PromotionStarted>("PromotionStarted").some((e) => e.promotionId === scheduled.id)).toBe(false);
  });

  it("cannot be activated twice", async () => {
    const running = await api.publish(promotion({ categoryId: (await api.category()).id }));
    expect(problem(await t.client.post(`/api/promotions/${running.id}/activate`), 409).detail).toBe("Promotion cannot move from Running to Running.");
  });

  it("cannot be activated after it has ended", async () => {
    const draft = await api.createPromotion(promotion({ categoryId: (await api.category()).id, starts: -10, ends: -1 }));
    expect(problem(await t.client.post(`/api/promotions/${draft.id}/activate`), 422).code).toBe("promotion_expired");
  });

  it("records why it was cancelled while running, and raises an ended event", async () => {
    const running = await api.publish(promotion({ categoryId: (await api.category()).id }));
    const cancelled = ok(await t.client.as("user3").post(`/api/promotions/${running.id}/cancel`, { reason: "Stock sold out" }));
    expect([cancelled.status, cancelled.cancelledBy, cancelled.cancellationReason, cancelled.appliesToday]).toEqual(["Cancelled", "user3", "Stock sold out", false]);
    const ended = t.events.received<PromotionEnded>("PromotionEnded").filter((e) => e.promotionId === running.id);
    expect(ended.map((e) => e.wasCancelled)).toEqual([true]);
  });

  it("can be cancelled as a draft without a body", async () => {
    const draft = await api.createPromotion(promotion({ categoryId: (await api.category()).id }));
    const cancelled = ok(await t.client.post(`/api/promotions/${draft.id}/cancel`));
    expect([cancelled.status, cancelled.cancellationReason]).toEqual(["Cancelled", null]);
  });

  it("can only be changed as a draft", async () => {
    const category = await api.category();
    const draft = await api.createPromotion(promotion({ categoryId: category.id }));
    const update = { name: "Renamed", discountType: "FixedAmount", value: 2, startsOn: day(1), endsOn: day(5), target: "Category", categoryId: category.id, minQuantity: 3 };
    const changed = ok(await t.client.put(`/api/promotions/${draft.id}`, update));
    ok(await t.client.post(`/api/promotions/${draft.id}/activate`));
    const body = problem(await t.client.put(`/api/promotions/${draft.id}`, update), 422);
    expect([changed.name, changed.description, changed.minQuantity]).toEqual(["Renamed", "2.00 off each unit", 3]);
    expect(body.code).toBe("promotion_not_draft");
  });

  it("does not find unknown records it names", async () => {
    expect(problem(await t.client.post("/api/promotions", promotion({ categoryId: 99999 })), 404).detail).toBe("Category 99999 was not found.");
    expect(problem(await t.client.post("/api/promotions", promotion({ productIds: [99999] })), 404).detail).toBe("Product 99999 was not found.");
    const withGroup = promotion({ categoryId: (await api.category()).id, groupId: 99999 });
    expect(problem(await t.client.post("/api/promotions", withGroup), 404).detail).toBe("Customer group 99999 was not found.");
  });

  it("has a unique code", async () => {
    const first = await api.createPromotion(promotion());
    const body = problem(await t.client.post("/api/promotions", { ...promotion(), code: first.code.toLowerCase() }), 409);
    expect(body.detail).toBe(`Promotion code ${first.code} is already in use.`);
  });

  it("reports invalid terms by field", async () => {
    const body = problem(await t.client.post("/api/promotions", { ...promotion({ value: 150, productIds: [] }), endsOn: day(-1) }), 400);
    expect(body.errors).toEqual({
      value: ["Must be at most 100."],
      endsOn: ["Must be on or after startsOn."],
      productIds: ["Required when the target is Products."],
    });
  });
});

describe("the promotion list", () => {
  it("is filtered by status, type and running date", async () => {
    const category = await api.category();
    const running = await api.publish(promotion({ categoryId: category.id, exclusive: true }));
    const scheduled = await api.publish(promotion({ value: 2, type: "FixedAmount", categoryId: category.id, starts: 40, ends: 50 }));
    await api.createPromotion(promotion({ categoryId: category.id }));
    const ids = async (query: string) => (await api.page(`/api/promotions?categoryId=${category.id}${query}`)).items.map((p: any) => p.id);
    expect((await api.page(`/api/promotions?categoryId=${category.id}`)).totalCount).toBe(3);
    expect(await ids("&discountType=FixedAmount")).toEqual([scheduled.id]);
    expect(await ids("&isExclusive=true")).toEqual([running.id]);
    expect(await ids(`&runsOn=${day(45)}`)).toEqual([scheduled.id]);
    expect(await ids("&status=Draft")).toHaveLength(1);
    expect(await ids("&target=AllProducts")).toEqual([]);
  });

  it("shows the latest start first", async () => {
    const category = await api.category();
    const early = await api.createPromotion(promotion({ categoryId: category.id, starts: 1 }));
    const late = await api.createPromotion(promotion({ categoryId: category.id, starts: 9 }));
    expect((await api.page(`/api/promotions?categoryId=${category.id}`)).items.map((p: any) => p.id)).toEqual([late.id, early.id]);
  });
});

describe("the promotion schedule", () => {
  it("starts and ends promotions as the days pass", async () => {
    const own = await startApp();
    try {
      const run = async () => ok(await own.client.post("/api/promotions/run-schedule"));
      const published = await own.api.publish(promotion({ categoryId: (await own.api.category()).id, starts: 2, ends: 4 }));
      const beforeStart = await run();
      await own.clock.advance(2 * dayMs);
      const startDay = await run();
      const sameDayAgain = await run();
      await own.clock.advance(3 * dayMs);
      const afterEnd = await run();
      expect(beforeStart.started).toEqual([]);
      expect(startDay).toEqual({ date: day(2), started: [published.code], ended: [] });
      expect(sameDayAgain.started).toEqual([]);
      expect(afterEnd).toEqual({ date: day(5), started: [], ended: [published.code] });
      expect(own.events.received<PromotionStarted>("PromotionStarted")).toHaveLength(1);
      expect(own.events.received<PromotionEnded>("PromotionEnded").map((e) => e.wasCancelled)).toEqual([false]);
      expect(ok(await own.client.get(`/api/promotions/${published.id}`)).status).toBe("Ended");
    } finally {
      await own.close();
    }
  });

  it("is run by the job on start-up and then at its interval", async () => {
    const own = await startApp();
    const messages: string[] = [];
    const job = createPromotionJob({
      promotions: own.app.services.promotions,
      clock: own.clock,
      intervalMs: 60 * 60_000,
      logger: { info: (message) => messages.push(message), error: (message) => messages.push(`error: ${message}`) },
    });
    try {
      const published = await own.api.publish(promotion({ starts: 1, ends: 3 }));
      job.start();
      await own.clock.advance(0);
      expect(messages).toEqual(["Promotion schedule job started."]);
      await own.clock.advance(dayMs);
      expect(messages.slice(1)).toEqual([`Promotion schedule for ${day(1)}: started ${published.code}; ended none.`]);
      const history = ok(await own.client.get(`/api/audit?entityType=Promotion&entityId=${published.id}`));
      expect(history.items[0]).toMatchObject({ actor: SystemActor, summary: "Status changed from Scheduled to Running" });
    } finally {
      job.stop();
      await own.close();
    }
  });
});
