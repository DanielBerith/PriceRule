import { afterAll, beforeAll, describe, expect, it } from "vitest";
import type { DateOnly } from "../../src/domain/common/dates.js";
import { created, ok, problem, uniqueCode } from "./support/client.js";
import { day, startApp, Today, type PriceApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: PriceApi;

beforeAll(async () => {
  t = await startApp();
  api = t.api;
});

afterAll(async () => {
  await t.close();
});

function postPrice(customerId: number, productId: number, unitPrice: number, validFrom: DateOnly, validTo: DateOnly | null = null) {
  return t.client.post("/api/customer-prices", { customerId, productId, unitPrice, validFrom, validTo });
}

describe("customers", () => {
  it("join a group, which counts its customers", async () => {
    const group = await api.group();
    const customer = await api.customer(group.id);
    expect([customer.customerGroupId, customer.customerGroupCode]).toEqual([group.id, group.code]);
    expect(ok(await t.client.get(`/api/customer-groups/${group.id}`)).customerCount).toBe(1);
  });

  it("need an existing group", async () => {
    const body = problem(await t.client.post("/api/customers", { number: uniqueCode("C"), name: "Customer 001", customerGroupId: 99999 }), 404);
    expect(body.detail).toBe("Customer group 99999 was not found.");
  });

  it("have a unique number", async () => {
    const customer = await api.customer();
    const body = problem(await t.client.post("/api/customers", { number: customer.number, name: "Customer 002" }), 409);
    expect(body.detail).toBe(`Customer number ${customer.number} is already in use.`);
  });

  it("can leave their group", async () => {
    const customer = await api.groupCustomer();
    const updated = ok(await t.client.put(`/api/customers/${customer.id}`, { name: "Customer 001", customerGroupId: null }));
    expect([updated.customerGroupId, updated.customerGroupCode]).toEqual([null, null]);
  });

  it("are filtered by group and by whether they have one", async () => {
    const group = await api.group();
    const member = await api.customer(group.id);
    const loner = await api.customer();
    const inGroup = await api.page(`/api/customers?customerGroupId=${group.id}`);
    const withoutGroup = await api.page("/api/customers?hasGroup=false&pageSize=100");
    expect(inGroup.items.map((c: any) => c.id)).toEqual([member.id]);
    const ids = withoutGroup.items.map((c: any) => c.id);
    expect(ids).toContain(loner.id);
    expect(ids).not.toContain(member.id);
  });

  it("can be reactivated", async () => {
    const customer = await api.customer();
    expect(ok(await t.client.post(`/api/customers/${customer.id}/deactivate`)).isActive).toBe(false);
    expect(ok(await t.client.post(`/api/customers/${customer.id}/activate`)).isActive).toBe(true);
  });

  it("groups are renamed and keep their code", async () => {
    const group = await api.group();
    const renamed = ok(await t.client.put(`/api/customer-groups/${group.id}`, { name: "Trade customers" }));
    expect([renamed.code, renamed.name]).toEqual([group.code, "Trade customers"]);
    const found = await api.page(`/api/customer-groups?search=${group.code}`);
    expect(found.items.map((g: any) => g.id)).toEqual([group.id]);
  });
});

describe("customer prices", () => {
  it("are agreed for a period", async () => {
    const customer = await api.customer();
    const product = await api.product(129);
    const price = created(await postPrice(customer.id, product.id, 99, day(-10), day(20)));
    expect([price.customerNumber, price.sku, price.unitPrice, price.basePrice, price.isValidToday]).toEqual([customer.number, product.sku, 99, 129, true]);
  });

  it("cannot overlap for the same product", async () => {
    const customer = await api.customer();
    const product = await api.product();
    const first = created(await postPrice(customer.id, product.id, 9, day(0), day(30)));
    const body = problem(await postPrice(customer.id, product.id, 8, day(30)), 422);
    expect(body.code).toBe("customer_price_overlap");
    expect(body.detail).toBe(`Customer price ${first.id} for the same customer and product already applies from 2026-03-16 to 2026-04-15.`);
    created(await postPrice(customer.id, product.id, 8, day(31)));
  });

  it("can change without clashing with themselves", async () => {
    const customer = await api.customer();
    const product = await api.product();
    const price = created(await postPrice(customer.id, product.id, 9, day(0), day(30)));
    const changed = ok(await t.client.put(`/api/customer-prices/${price.id}`, { unitPrice: 8.5, validFrom: day(0), validTo: day(60) }));
    expect([changed.unitPrice, changed.validTo]).toEqual([8.5, day(60)]);
  });

  it("can be withdrawn", async () => {
    const customer = await api.customer();
    const product = await api.product();
    const price = created(await postPrice(customer.id, product.id, 9, day(0)));
    expect((await t.client.delete(`/api/customer-prices/${price.id}`)).status).toBe(204);
    problem(await t.client.get(`/api/customer-prices/${price.id}`), 404);
  });

  it("are listed by the date they apply", async () => {
    const customer = await api.customer();
    const product = await api.product();
    const past = created(await postPrice(customer.id, product.id, 9, day(-60), day(-1)));
    const current = created(await postPrice(customer.id, product.id, 8, day(0)));
    const all = await api.page(`/api/customer-prices?customerId=${customer.id}`);
    const today = await api.page(`/api/customer-prices?customerId=${customer.id}&validOn=${Today}`);
    expect(all.items.map((p: any) => p.id)).toEqual([past.id, current.id]);
    expect(today.items.map((p: any) => p.id)).toEqual([current.id]);
    expect(all.items[0].isValidToday).toBe(false);
  });

  it("need an existing customer and product", async () => {
    const product = await api.product();
    const customer = await api.customer();
    expect(problem(await postPrice(99999, product.id, 9, day(0)), 404).detail).toBe("Customer 99999 was not found.");
    expect(problem(await postPrice(customer.id, 99999, 9, day(0)), 404).detail).toBe("Product 99999 was not found.");
  });
});
