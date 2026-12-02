import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, ok, problem, uniqueCode } from "./support/client.js";
import { day, promotion, startApp, Today, type PriceApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: PriceApi;

beforeAll(async () => {
  t = await startApp();
  api = t.api;
});

afterAll(async () => {
  await t.close();
});

async function history(entityType: string, id: number): Promise<any[]> {
  return (await api.page(`/api/audit?entityType=${entityType}&entityId=${id}`)).items;
}

describe("the audit trail", () => {
  it("follows a price list from creation to its new end date", async () => {
    const list = await api.list((await api.group()).id, Today, null, [(await api.product()).id, 9]);
    await api.as("user2").activateList(list.id);
    ok(await t.client.as("user3").post(`/api/price-lists/${list.id}/end`, { validTo: day(10) }));
    const entries = await history("PriceList", list.id);
    expect(entries.map((e) => e.summary)).toEqual(["Changed validTo", "Status changed from Draft to Active", "PriceList created"]);
    expect(entries.map((e) => e.actor)).toEqual(["user3", "user2", "user1"]);
    expect(entries[0].changes.validTo).toEqual({ from: null, to: "2026-03-26" });
    expect(entries[1].changes.activatedBy).toEqual({ from: null, to: "user2" });
  });

  it("records price list entries with their breaks", async () => {
    const list = await api.list((await api.group()).id, Today, null);
    const product = await api.product();
    await api.setEntry(list.id, product.id, 9);
    await api.setEntry(list.id, product.id, 8.5, [[10, 8]]);
    const entries = (await api.page("/api/audit?entityType=PriceListEntry&pageSize=2")).items;
    const [updated, added] = entries;
    expect([updated.action, updated.entityId]).toEqual(["Updated", added.entityId]);
    expect(updated.changes.unitPrice).toEqual({ from: 9, to: 8.5 });
    expect(updated.changes.breaks.to).toEqual([{ minQuantity: 10, unitPrice: 8 }]);
    expect([added.summary, added.changes.priceListId]).toEqual(["PriceListEntry created", list.id]);
  });

  it("records who cancelled a promotion and why", async () => {
    const running = await api.publish(promotion({ categoryId: (await api.category()).id }));
    ok(await t.client.as("user9").post(`/api/promotions/${running.id}/cancel`, { reason: "Supplier price rise" }));
    const latest = (await history("Promotion", running.id))[0];
    expect([latest.summary, latest.actor]).toEqual(["Status changed from Running to Cancelled", "user9"]);
    expect(latest.changes.cancellationReason).toEqual({ from: null, to: "Supplier price rise" });
  });

  it("keeps the values of a withdrawn customer price", async () => {
    const customer = await api.customer();
    const product = await api.product();
    const price = created(await t.client.post("/api/customer-prices", { customerId: customer.id, productId: product.id, unitPrice: 9.25, validFrom: Today }));
    expect((await t.client.as("user5").delete(`/api/customer-prices/${price.id}`)).status).toBe(204);
    const deleted = (await history("CustomerPrice", price.id))[0];
    expect([deleted.summary, deleted.actor, deleted.action]).toEqual(["CustomerPrice deleted", "user5", "Deleted"]);
    expect(deleted.changes.unitPrice).toBe(9.25);
  });

  it("summarises a deactivation", async () => {
    const product = await api.product();
    ok(await t.client.post(`/api/products/${product.id}/deactivate`));
    expect((await history("Product", product.id))[0].summary).toBe("Product deactivated");
  });

  it("is filtered by actor and action", async () => {
    const actor = uniqueCode("auditor");
    await api.as(actor).category();
    await api.as(actor).group();
    expect((await api.page(`/api/audit?actor=${actor}`)).totalCount).toBe(2);
    const createdCategories = (await api.page(`/api/audit?actor=${actor}&action=Created&entityType=Category`)).items;
    expect(createdCategories.map((e: any) => e.entityType)).toEqual(["Category"]);
  });
});

describe("problem details", () => {
  it("are a 404 for unknown records", async () => {
    expect(problem(await t.client.get("/api/price-lists/424242"), 404)).toMatchObject({
      status: 404,
      title: "Not found.",
      detail: "Price list 424242 was not found.",
    });
  });

  it("are a 400 with field errors for invalid input", async () => {
    const body = problem(await t.client.get(`/api/promotions?search=${"x".repeat(101)}&pageSize=101&status=Lost`), 400);
    expect(body.title).toBe("One or more validation errors occurred.");
    expect(body.errors).toEqual({
      search: ["Must be at most 100 characters."],
      status: ["Must be one of: Draft, Scheduled, Running, Ended, Cancelled."],
      pageSize: ["Must be between 1 and 100."],
    });
  });

  it("are a 400 for a body that is not JSON", async () => {
    expect(problem(await t.client.raw("POST", "/api/quotes", "{ not json"), 400).title).toBe("The request could not be read.");
  });

  it("are a 422 with a code for a broken business rule", async () => {
    const list = await api.list((await api.group()).id, day(-30), day(-1), [(await api.product()).id, 9]);
    expect(problem(await t.client.post(`/api/price-lists/${list.id}/activate`), 422)).toMatchObject({
      title: "A business rule was broken.",
      code: "price_list_expired",
      detail: `Price list ${list.code} applies from 2026-02-14 to 2026-03-15 and cannot be activated any more.`,
    });
  });

  it("are a 409 with a code for an invalid status change", async () => {
    const list = await api.list((await api.group()).id, Today, null);
    ok(await t.client.post(`/api/price-lists/${list.id}/archive`));
    expect(problem(await t.client.post(`/api/price-lists/${list.id}/archive`), 409)).toMatchObject({
      title: "Invalid status transition.",
      code: "invalid_status_transition",
      detail: "Price list cannot move from Archived to Archived.",
    });
  });

  it("are a 409 without a code for a duplicate", async () => {
    const group = await api.group();
    const body = problem(await t.client.post("/api/customer-groups", { code: group.code, name: "Again" }), 409);
    expect(body.title).toBe("Conflict.");
    expect(body.code).toBeUndefined();
  });

  it("are a 404 for a route id that is not a number", async () => {
    problem(await t.client.get("/api/promotions/abc"), 404);
  });
});
