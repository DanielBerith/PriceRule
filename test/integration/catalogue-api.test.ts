import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, ok, problem, uniqueCode } from "./support/client.js";
import { startApp, type PriceApi, type TestApp } from "./support/harness.js";

let t: TestApp;
let api: PriceApi;

beforeAll(async () => {
  t = await startApp();
  api = t.api;
});

afterAll(async () => {
  await t.close();
});

describe("categories", () => {
  it("are created, renamed and count their products", async () => {
    const category = await api.category();
    await api.product(10, category.id);
    await api.product(10, category.id);
    const renamed = ok(await t.client.put(`/api/categories/${category.id}`, { name: "Hand tools" }));
    expect([renamed.name, renamed.productCount, renamed.code]).toEqual(["Hand tools", 2, category.code]);
    expect(ok(await t.client.get(`/api/categories/${category.id}`)).productCount).toBe(2);
  });

  it("have a unique code", async () => {
    const category = await api.category();
    const body = problem(await t.client.post("/api/categories", { code: category.code.toLowerCase(), name: "Again" }), 409);
    expect(body.detail).toBe(`Category code ${category.code} is already in use.`);
  });

  it("are searched by code or name", async () => {
    const category = await api.category();
    const found = await api.page(`/api/categories?search=${category.code.slice(3)}`);
    expect(found.items.map((c: any) => c.id)).toEqual([category.id]);
  });
});

describe("products", () => {
  it("are created with their category code", async () => {
    const category = await api.category();
    const response = await t.client.post("/api/products", { sku: "tl-hammer-x1", name: "Claw hammer", categoryId: category.id, basePrice: 24 });
    const product = created(response);
    expect([product.sku, product.categoryCode, product.basePrice, product.isActive]).toEqual(["TL-HAMMER-X1", category.code, 24, true]);
    expect(response.location).toBe(`/api/products/${product.id}`);
  });

  it("have a unique SKU", async () => {
    const product = await api.product();
    const body = problem(await t.client.post("/api/products", { sku: product.sku, name: "Again", categoryId: product.categoryId, basePrice: 5 }), 409);
    expect(body.detail).toBe(`SKU ${product.sku} is already in use.`);
  });

  it("need an existing category", async () => {
    const body = problem(await t.client.post("/api/products", { sku: uniqueCode("SKU"), name: "Product", categoryId: 99999, basePrice: 5 }), 404);
    expect(body.detail).toBe("Category 99999 was not found.");
  });

  it("move category and change their base price", async () => {
    const product = await api.product(24);
    const other = await api.category();
    const updated = ok(await t.client.put(`/api/products/${product.id}`, { name: "Claw hammer", categoryId: other.id, basePrice: 25.5 }));
    expect([updated.categoryId, updated.categoryCode, updated.basePrice]).toEqual([other.id, other.code, 25.5]);
  });

  it("refuse to be deactivated twice", async () => {
    const product = await api.product();
    expect(ok(await t.client.post(`/api/products/${product.id}/deactivate`)).isActive).toBe(false);
    expect(problem(await t.client.post(`/api/products/${product.id}/deactivate`), 422).code).toBe("product_already_inactive");
    expect(ok(await t.client.post(`/api/products/${product.id}/activate`)).isActive).toBe(true);
  });

  it("are filtered by category and activity", async () => {
    const category = await api.category();
    const active = await api.product(10, category.id);
    const inactive = await api.product(10, category.id);
    ok(await t.client.post(`/api/products/${inactive.id}/deactivate`));
    expect((await api.page(`/api/products?categoryId=${category.id}`)).totalCount).toBe(2);
    const onlyActive = await api.page(`/api/products?categoryId=${category.id}&isActive=true`);
    expect(onlyActive.items.map((p: any) => p.id)).toEqual([active.id]);
  });

  it("are paged in SKU order", async () => {
    const category = await api.category();
    for (let i = 0; i < 5; i++) {
      await api.product(10, category.id);
    }
    const page = await api.page(`/api/products?categoryId=${category.id}&page=2&pageSize=2`);
    expect([page.totalCount, page.totalPages, page.items.length, page.hasPreviousPage, page.hasNextPage]).toEqual([5, 3, 2, true, true]);
    expect(page.items[0].sku < page.items[1].sku).toBe(true);
  });

  it("are not found when unknown", async () => {
    expect(problem(await t.client.get("/api/products/99999"), 404).detail).toBe("Product 99999 was not found.");
  });
});
