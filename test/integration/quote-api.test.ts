import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { ok, problem } from "./support/client.js";
import { day, promotion, startApp, Today, type PriceApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: PriceApi;

/** Each test prices products of its own for a customer in a group of its own, so the group price list decides. */
beforeAll(async () => {
  t = await startApp();
  api = t.api;
});

afterAll(async () => {
  await t.close();
});

describe("a quote", () => {
  it("gives a group customer the group price with the reason", async () => {
    const customer = await api.groupCustomer();
    const product = await api.product(24);
    const list = await api.activeList(customer.customerGroupId, [product.id, 20]);
    const quote = await api.quote(customer.id, [product.id, 3]);
    expect(quote.lines).toHaveLength(1);
    const line = quote.lines[0];
    expect([line.priceSource, line.netUnitPrice, line.netAmount]).toEqual(["GroupPriceList", 20, 60]);
    expect(line.rules.map((r: any) => [r.reference, r.applied])).toEqual([
      [list.code, true],
      [product.sku, false],
    ]);
    expect([quote.customerNumber, quote.customerGroupCode, quote.rulesApplied]).toEqual([customer.number, customer.customerGroupCode, [list.code]]);
  });

  it("uses a customer price before the group list, and keeps it net", async () => {
    const customer = await api.groupCustomer();
    const product = await api.product(129);
    await api.activeList(customer.customerGroupId, [product.id, 110]);
    ok(await t.client.post("/api/customer-prices", { customerId: customer.id, productId: product.id, unitPrice: 99, validFrom: day(-1) }), 201);
    await api.publish(promotion({ value: 50, productIds: [product.id] }));
    const line = (await api.quote(customer.id, [product.id, 1])).lines[0];
    expect([line.priceSource, line.netUnitPrice]).toEqual(["CustomerPrice", 99]);
    expect(line.rules.map((r: any) => [r.rule, r.applied])).toEqual([
      ["CustomerPrice", true],
      ["GroupPriceList", false],
      ["BasePrice", false],
      ["Promotion", false],
    ]);
  });

  it("applies volume breaks and promotions after the list price", async () => {
    const customer = await api.groupCustomer();
    const category = await api.category();
    const product = await api.product(24, category.id);
    const list = await api.list(customer.customerGroupId, Today, null);
    await api.setEntry(list.id, product.id, 22, [
      [10, 20],
      [50, 18.5],
    ]);
    await api.activateList(list.id);
    const sale = await api.publish(promotion({ value: 10, categoryId: category.id }));
    const line = (await api.quote(customer.id, [product.id, 12])).lines[0];
    expect([line.listUnitPrice, line.unitPrice, line.netUnitPrice]).toEqual([22, 20, 18]);
    expect([line.grossAmount, line.discountAmount, line.netAmount]).toEqual([264, 48, 216]);
    expect(line.summary).toBe(`${list.code} 22.00, then ${list.code} from 10 20.00, then ${sale.code} 18.00`);
    expect(line.rules).toContainEqual(expect.objectContaining({ rule: "VolumeBreak", applied: false, reason: "From 50 units the price would be 18.50; the line has 12." }));
  });

  it("lets an exclusive promotion replace smaller combinable ones", async () => {
    const customer = await api.groupCustomer();
    const category = await api.category();
    const product = await api.product(10, category.id);
    await api.activeList(customer.customerGroupId, [product.id, 6.8]);
    const combinable = await api.publish(promotion({ value: 0.5, type: "FixedAmount", productIds: [product.id] }));
    const exclusive = await api.publish(promotion({ value: 15, categoryId: category.id, exclusive: true }));
    const line = (await api.quote(customer.id, [product.id, 1])).lines[0];
    expect(line.netUnitPrice).toBe(5.78);
    expect(line.rules.find((r: any) => r.reference === exclusive.code).applied).toBe(true);
    expect(line.rules.find((r: any) => r.reference === combinable.code).applied).toBe(false);
  });

  it("explains group and quantity limits", async () => {
    const customer = await api.groupCustomer();
    const otherGroup = await api.group();
    const product = await api.product(10);
    await api.activeList(customer.customerGroupId, [product.id, 10]);
    await api.publish(promotion({ value: 10, productIds: [product.id], groupId: otherGroup.id }));
    await api.publish(promotion({ value: 5, productIds: [product.id], minQuantity: 20 }));
    const line = (await api.quote(customer.id, [product.id, 19])).lines[0];
    expect(line.netUnitPrice).toBe(10);
    const reasons = line.rules.filter((r: any) => r.rule === "Promotion").map((r: any) => r.reason);
    expect(reasons[0]).toContain(`is only for customer group ${otherGroup.code}.`);
    expect(reasons[1]).toContain("needs at least 20 units on the line; this line has 19.");
  });

  it("ignores draft promotions and lists", async () => {
    const customer = await api.groupCustomer();
    const product = await api.product(12);
    await api.list(customer.customerGroupId, Today, null, [product.id, 5]);
    await api.createPromotion(promotion({ value: 50, productIds: [product.id] }));
    const line = (await api.quote(customer.id, [product.id, 1])).lines[0];
    expect([line.priceSource, line.netUnitPrice]).toEqual(["BasePrice", 12]);
    expect(line.rules[0].reason).toBe(`No price list for customer group ${customer.customerGroupCode} is in force on ${Today}.`);
  });

  it("uses the lists and promotions of a later date when asked", async () => {
    const customer = await api.groupCustomer();
    const product = await api.product(12);
    const current = await api.activeList(customer.customerGroupId, [product.id, 10]);
    ok(await t.client.post(`/api/price-lists/${current.id}/end`, { validTo: day(29) }));
    const next = await api.activateList((await api.list(customer.customerGroupId, day(30), null, [product.id, 11])).id);
    await api.publish(promotion({ value: 10, productIds: [product.id], starts: 30, ends: 40 }));
    const today = await api.quote(customer.id, [product.id, 1]);
    const later = ok(await api.postQuote(customer.id, day(35), [product.id, 1]));
    expect(today.netTotal).toBe(10);
    expect([later.date, later.netTotal, later.lines[0].rules[0].reference]).toEqual([day(35), 9.9, next.code]);
  });

  it("finds products by SKU in any case", async () => {
    const product = await api.product(12);
    const quote = ok(await t.client.post("/api/quotes", { lines: [{ sku: ` ${product.sku.toLowerCase()} `, quantity: 2 }] }));
    expect([quote.lines[0].productId, quote.netTotal, quote.customerId, quote.date]).toEqual([product.id, 24, null, Today]);
  });

  it("reports unknown products by line", async () => {
    const body = problem(await t.client.post("/api/quotes", { lines: [{ sku: "NO-SUCH-SKU", quantity: 1 }, { productId: 99999, quantity: 1 }] }), 400);
    expect(body.errors).toEqual({
      "lines[0].sku": ["There is no product with SKU NO-SUCH-SKU."],
      "lines[1].productId": ["There is no product 99999."],
    });
  });

  it("refuses the same product on two lines", async () => {
    const product = await api.product();
    expect(problem(await api.postQuote(null, null, [product.id, 1], [product.id, 2]), 422).code).toBe("duplicate_product");
  });

  it("refuses inactive customers and products", async () => {
    const customer = await api.customer();
    const product = await api.product();
    ok(await t.client.post(`/api/customers/${customer.id}/deactivate`));
    const retired = await api.product();
    ok(await t.client.post(`/api/products/${retired.id}/deactivate`));
    expect(problem(await api.postQuote(customer.id, null, [product.id, 1]), 422).code).toBe("customer_inactive");
    expect(problem(await api.postQuote(null, null, [retired.id, 1]), 422).code).toBe("product_inactive");
  });

  it("does not find an unknown customer", async () => {
    const product = await api.product();
    expect(problem(await api.postQuote(99999, null, [product.id, 1]), 404).detail).toBe("Customer 99999 was not found.");
  });

  it("changes nothing", async () => {
    const product = await api.product();
    const count = async () => ok(await t.client.get("/api/audit?pageSize=1")).totalCount;
    const before = await count();
    await api.quote(null, [product.id, 1]);
    expect(await count()).toBe(before);
  });
});

describe("the price of one product", () => {
  it("is one quote line", async () => {
    const customer = await api.groupCustomer();
    const product = await api.product(24);
    await api.activeList(customer.customerGroupId, [product.id, 20]);
    const line = ok(await t.client.get(`/api/products/${product.id}/price?customerId=${customer.id}&quantity=5`));
    expect([line.lineNumber, line.quantity, line.netUnitPrice, line.netAmount]).toEqual([1, 5, 20, 100]);
  });

  it("is for one unit without a customer by default", async () => {
    const product = await api.product(24);
    const line = ok(await t.client.get(`/api/products/${product.id}/price`));
    expect([line.quantity, line.priceSource, line.netAmount]).toEqual([1, "BasePrice", 24]);
  });

  it("is refused for an inactive customer", async () => {
    const customer = await api.customer();
    const product = await api.product();
    ok(await t.client.post(`/api/customers/${customer.id}/deactivate`));
    expect(problem(await t.client.get(`/api/products/${product.id}/price?customerId=${customer.id}`), 422).code).toBe("customer_inactive");
  });
});

describe("the general price list", () => {
  it("applies to products the group list does not cover", async () => {
    const own = await startApp();
    try {
      const customer = await own.api.groupCustomer();
      const covered = await own.api.product(24);
      const uncovered = await own.api.product(12);
      const general = await own.api.activeList(null, [covered.id, 22], [uncovered.id, 11]);
      const group = await own.api.activeList(customer.customerGroupId, [covered.id, 20]);
      const quote = await own.api.quote(customer.id, [covered.id, 1], [uncovered.id, 1]);
      expect(quote.lines.map((l: any) => [l.priceSource, l.netUnitPrice])).toEqual([
        ["GroupPriceList", 20],
        ["GeneralPriceList", 11],
      ]);
      expect(quote.lines[1].rules[0].reason).toBe(
        `Price list ${group.code}, the price list of customer group ${customer.customerGroupCode}, has no price for ${uncovered.sku}.`,
      );
      expect([quote.rulesApplied, quote.lineCount, quote.quantity, quote.netTotal]).toEqual([[group.code, general.code], 2, 2, 31]);
    } finally {
      await own.close();
    }
  });
});
