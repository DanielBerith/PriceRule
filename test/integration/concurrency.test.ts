import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { PriceListActivated } from "../../src/domain/price-lists/price-list-events.js";
import type { PromotionStarted } from "../../src/domain/promotions/promotion-events.js";
import { ok } from "./support/client.js";
import { day, promotion, startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(async () => {
  await t.close();
});

const statuses = (responses: { status: number }[], status: number) => responses.filter((r) => r.status === status).length;

describe("requests at the same time", () => {
  it("leave only one of several overlapping lists active", async () => {
    const group = await t.api.group();
    const product = await t.api.product();
    const drafts = [];
    for (let i = 0; i < 6; i++) {
      drafts.push(await t.api.list(group.id, day(i), null, [product.id, 10 - i]));
    }
    const responses = await Promise.all(drafts.map((d) => t.client.as(`user${d.id}`).post(`/api/price-lists/${d.id}/activate`)));
    expect([statuses(responses, 200), statuses(responses, 422)]).toEqual([1, 5]);
    expect((await t.api.page(`/api/price-lists?customerGroupId=${group.id}&status=Active`)).totalCount).toBe(1);
    expect(t.events.received<PriceListActivated>("PriceListActivated")).toHaveLength(1);
  });

  it("activate the same list once", async () => {
    const list = await t.api.list((await t.api.group()).id, Today, null, [(await t.api.product()).id, 9]);
    const responses = await Promise.all(Array.from({ length: 4 }, () => t.client.post(`/api/price-lists/${list.id}/activate`)));
    expect([statuses(responses, 200), statuses(responses, 409)]).toEqual([1, 3]);
    expect(t.events.received<PriceListActivated>("PriceListActivated")).toHaveLength(1);
  });

  it("keep only one of several overlapping customer prices", async () => {
    const customer = await t.api.customer();
    const product = await t.api.product();
    const responses = await Promise.all(
      Array.from({ length: 6 }, (_, i) =>
        t.client.post("/api/customer-prices", { customerId: customer.id, productId: product.id, unitPrice: 9 - i, validFrom: day(i), validTo: day(30) }),
      ),
    );
    expect([statuses(responses, 201), statuses(responses, 422)]).toEqual([1, 5]);
    expect((await t.api.page(`/api/customer-prices?customerId=${customer.id}`)).totalCount).toBe(1);
  });

  it("start a promotion once when it is activated twice", async () => {
    const draft = await t.api.createPromotion(promotion({ categoryId: (await t.api.category()).id }));
    const responses = await Promise.all(Array.from({ length: 4 }, () => t.client.post(`/api/promotions/${draft.id}/activate`)));
    expect([statuses(responses, 200), statuses(responses, 409)]).toEqual([1, 3]);
    expect(t.events.received<PromotionStarted>("PromotionStarted")).toHaveLength(1);
  });

  it("start each promotion once when the schedule runs several times", async () => {
    const category = await t.api.category();
    const codes = [];
    for (let i = 0; i < 3; i++) {
      codes.push((await t.api.publish(promotion({ categoryId: category.id, starts: 1, ends: 10 }))).code);
    }
    await t.clock.advance(86_400_000);
    const runs = await Promise.all(Array.from({ length: 4 }, async () => ok(await t.client.post("/api/promotions/run-schedule"))));
    expect(runs.flatMap((r) => r.started).sort()).toEqual([...codes].sort());
    expect(t.events.received<PromotionStarted>("PromotionStarted")).toHaveLength(3);
    expect((await t.api.page("/api/promotions?status=Running")).totalCount).toBe(3);
  });
});
