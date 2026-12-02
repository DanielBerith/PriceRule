import { afterAll, beforeAll, describe, expect, it } from "vitest";
import type { PriceListActivated } from "../../src/domain/price-lists/price-list-events.js";
import { created, ok, problem, uniqueCode } from "./support/client.js";
import { day, startApp, type PriceApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: PriceApi;

beforeAll(async () => {
  t = await startApp();
  api = t.api;
});

afterAll(async () => {
  await t.close();
});

describe("a price list", () => {
  it("starts as a draft for its group", async () => {
    const group = await api.group();
    const response = await api.postList(group.id, day(0), day(90), "trade-x1");
    const list = created(response);
    expect([list.code, list.customerGroupCode, list.isGeneral, list.status, list.isInForceToday]).toEqual(["TRADE-X1", group.code, false, "Draft", false]);
    expect(list.allowedTransitions).toEqual(["Active", "Archived"]);
    expect(response.location).toBe(`/api/price-lists/${list.id}`);
  });

  it("takes a price and volume breaks per product", async () => {
    const group = await api.group();
    const product = await api.product(24);
    const list = await api.list(group.id, day(0), null);
    const updated = await api.setEntry(list.id, product.id, 22, [
      [50, 18.5],
      [10, 20],
    ]);
    expect(updated.entries).toEqual([
      {
        productId: product.id,
        sku: product.sku,
        productName: "Product",
        unitPrice: 22,
        basePrice: 24,
        breaks: [
          { minQuantity: 10, unitPrice: 20 },
          { minQuantity: 50, unitPrice: 18.5 },
        ],
      },
    ]);
  });

  it("refuses a break that is not cheaper", async () => {
    const list = await api.list((await api.group()).id, day(0), null);
    const body = problem(await api.putEntry(list.id, (await api.product()).id, 9, [[10, 9]]), 422);
    expect(body.code).toBe("break_price_not_lower");
    expect(body.detail).toBe("The price from 10 units (9.00) must be lower than the price for fewer units (9.00).");
  });

  it("does not find a price for an unknown product", async () => {
    const list = await api.list((await api.group()).id, day(0), null);
    expect(problem(await api.putEntry(list.id, 99999, 9), 404).detail).toBe("Product 99999 was not found.");
  });

  it("can lose a price while a draft", async () => {
    const keep = await api.product();
    const drop = await api.product();
    const list = await api.list((await api.group()).id, day(0), null, [keep.id, 9], [drop.id, 8]);
    const updated = ok(await t.client.delete(`/api/price-lists/${list.id}/entries/${drop.id}`));
    expect(updated.entries.map((e: any) => e.productId)).toEqual([keep.id]);
    expect(problem(await t.client.delete(`/api/price-lists/${list.id}/entries/${drop.id}`), 422).code).toBe("entry_not_found");
  });

  it("is listed with its entries sorted by SKU", async () => {
    const products = [await api.product(), await api.product(), await api.product()];
    const list = await api.list((await api.group()).id, day(0), null, ...products.map((p): [number, number] => [p.id, 5]));
    const skus = ok(await t.client.get(`/api/price-lists/${list.id}`)).entries.map((e: any) => e.sku);
    expect(skus).toEqual([...skus].sort());
  });

  it("is not found for an unknown group", async () => {
    expect(problem(await api.postList(99999, day(0)), 404).detail).toBe("Customer group 99999 was not found.");
  });
});

describe("activating a price list", () => {
  it("puts it in force and raises an event", async () => {
    const group = await api.group();
    const product = await api.product();
    const list = await api.list(group.id, day(0), day(90), [product.id, 9]);
    const active = await api.as("user7").activateList(list.id);
    expect([active.status, active.isInForceToday, active.activatedBy]).toEqual(["Active", true, "user7"]);
    const activated = t.events.received<PriceListActivated>("PriceListActivated").filter((e) => e.priceListId === list.id);
    expect(activated).toMatchObject([{ customerGroupId: group.id, validFrom: day(0), validTo: day(90), activatedBy: "user7", code: list.code }]);
  });

  it("is refused for an empty list", async () => {
    const list = await api.list((await api.group()).id, day(0), null);
    expect(problem(await t.client.post(`/api/price-lists/${list.id}/activate`), 422).code).toBe("price_list_empty");
  });

  it("is refused for a second overlapping list for the group", async () => {
    const group = await api.group();
    const product = await api.product();
    const current = await api.activeList(group.id, [product.id, 9]);
    const next = await api.list(group.id, day(30), null, [product.id, 9.5]);
    const body = problem(await t.client.post(`/api/price-lists/${next.id}/activate`), 422);
    expect(body.code).toBe("price_list_overlap");
    expect(body.detail).toContain(`overlaps active price list ${current.code}`);
  });

  it("lets the next list follow on once the current one is ended", async () => {
    const group = await api.group();
    const product = await api.product();
    const current = await api.activeList(group.id, [product.id, 9]);
    const next = await api.list(group.id, day(30), null, [product.id, 9.5]);
    const ended = ok(await t.client.post(`/api/price-lists/${current.id}/end`, { validTo: day(29) }));
    const activated = await api.activateList(next.id);
    expect(ended.validTo).toBe(day(29));
    expect([activated.status, activated.isInForceToday]).toEqual(["Active", false]);
  });

  it("freezes the prices", async () => {
    const product = await api.product();
    const list = await api.activeList((await api.group()).id, [product.id, 9]);
    expect(problem(await api.putEntry(list.id, product.id, 8), 422).code).toBe("price_list_not_draft");
    expect(problem(await t.client.put(`/api/price-lists/${list.id}`, { name: "Renamed", validFrom: day(0) }), 422).code).toBe("price_list_not_draft");
  });

  it("cannot happen again once archived", async () => {
    const list = await api.activeList((await api.group()).id, [(await api.product()).id, 9]);
    const archived = ok(await t.client.post(`/api/price-lists/${list.id}/archive`));
    const body = problem(await t.client.post(`/api/price-lists/${list.id}/activate`), 409);
    expect([archived.status, archived.allowedTransitions, archived.isInForceToday]).toEqual(["Archived", [], false]);
    expect(body.code).toBe("invalid_status_transition");
    expect(body.detail).toBe("Price list cannot move from Archived to Active.");
  });

  it("keeps general lists apart from group lists", async () => {
    const own = await startApp();
    try {
      const product = await own.api.product();
      const general = await own.api.activeList(null, [product.id, 9]);
      const group = await own.api.activeList((await own.api.group()).id, [product.id, 8]);
      const secondGeneral = await own.api.list(null, day(10), day(20), [product.id, 8.5]);
      const generalOnly = ok(await own.client.get("/api/price-lists?isGeneral=true"));
      const overlap = problem(await own.client.post(`/api/price-lists/${secondGeneral.id}/activate`), 422);
      expect([general.isGeneral, group.isGeneral]).toEqual([true, false]);
      expect(generalOnly.items.map((l: any) => l.id).sort()).toEqual([general.id, secondGeneral.id].sort());
      expect(overlap.code).toBe("price_list_overlap");
    } finally {
      await own.close();
    }
  });
});

describe("other price list changes", () => {
  it("move a draft to another group and period", async () => {
    const list = await api.list((await api.group()).id, day(0), null);
    const other = await api.group();
    const updated = ok(await t.client.put(`/api/price-lists/${list.id}`, { name: "Moved", customerGroupId: other.id, validFrom: day(5), validTo: day(50) }));
    expect([updated.name, updated.customerGroupCode, updated.validFrom, updated.validTo]).toEqual(["Moved", other.code, day(5), day(50)]);
  });

  it("refuse to end a list in the past", async () => {
    const list = await api.activeList((await api.group()).id, [(await api.product()).id, 9]);
    expect(problem(await t.client.post(`/api/price-lists/${list.id}/end`, { validTo: day(-1) }), 422).code).toBe("end_in_past");
  });

  it("copy a list into a new draft with the same prices", async () => {
    const group = await api.group();
    const product = await api.product();
    const list = await api.activeList(group.id, [product.id, 9]);
    const response = await t.client.post(`/api/price-lists/${list.id}/copy`, { code: uniqueCode("COPY"), name: "Next", validFrom: day(60) });
    const copy = created(response);
    expect([copy.status, copy.customerGroupId, copy.validFrom]).toEqual(["Draft", group.id, day(60)]);
    expect(copy.entries.map((e: any) => [e.productId, e.unitPrice])).toEqual([[product.id, 9]]);
    expect(response.location).toBe(`/api/price-lists/${copy.id}`);
    const again = problem(await t.client.post(`/api/price-lists/${list.id}/copy`, { code: copy.code, name: "Again", validFrom: day(60) }), 409);
    expect(again.detail).toBe(`Price list code ${copy.code} is already in use.`);
  });

  it("are filtered by group, status, date and product", async () => {
    const group = await api.group();
    const product = await api.product();
    const active = await api.activeList(group.id, [product.id, 9]);
    const draft = await api.list(group.id, day(100), null, [product.id, 9.5]);
    await api.list(group.id, day(100), null);
    const all = await api.page(`/api/price-lists?customerGroupId=${group.id}`);
    const drafts = await api.page(`/api/price-lists?customerGroupId=${group.id}&status=draft`);
    const inForce = await api.page(`/api/price-lists?customerGroupId=${group.id}&inForceOn=${day(5)}`);
    const withProduct = await api.page(`/api/price-lists?productId=${product.id}`);
    expect([all.totalCount, drafts.totalCount]).toEqual([3, 2]);
    expect(inForce.items.map((l: any) => l.id)).toEqual([active.id]);
    expect(withProduct.items.map((l: any) => l.id)).toEqual([draft.id, active.id]);
    expect(withProduct.items[0].entryCount).toBe(1);
  });
});
