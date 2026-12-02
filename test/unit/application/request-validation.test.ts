import { describe, expect, it } from "vitest";
import { ProductService } from "../../../src/application/catalogue/product-service.js";
import { RequestValidationError, type FieldErrors } from "../../../src/application/common/errors.js";
import { CodeMessage } from "../../../src/application/common/validation.js";
import { CustomerPriceService } from "../../../src/application/customers/customer-price-service.js";
import { CustomerService } from "../../../src/application/customers/customer-service.js";
import { PriceListService } from "../../../src/application/price-lists/price-list-service.js";
import { PromotionService } from "../../../src/application/promotions/promotion-service.js";
import { QuoteService } from "../../../src/application/quotes/quote-service.js";
import type { AppUnitOfWork } from "../../../src/application/repositories.js";
import { day } from "../support/test-data.js";

/** Requests are checked before the unit of work is touched, so reaching it means the request passed. */
class Passed extends Error {}

const uow: AppUnitOfWork = {
  write: () => Promise.reject(new Passed()),
  read: () => {
    throw new Passed();
  },
};

const products = new ProductService(uow);
const customers = new CustomerService(uow);
const customerPrices = new CustomerPriceService(uow);
const priceLists = new PriceListService(uow);
const promotions = new PromotionService(uow);
const quotes = new QuoteService(uow);

async function errorsOf(action: () => unknown): Promise<FieldErrors> {
  try {
    await action();
  } catch (error) {
    if (error instanceof RequestValidationError) {
      return error.errors;
    }
    if (error instanceof Passed) {
      return {};
    }
    throw error;
  }
  return {};
}

const promotion = (overrides: Record<string, unknown> = {}) => ({
  code: "SPRING",
  name: "Spring sale",
  discountType: "Percentage",
  value: 10,
  startsOn: day(0),
  endsOn: day(10),
  target: "AllProducts",
  ...overrides,
});

describe("product requests", () => {
  it("pass when complete", async () => {
    expect(await errorsOf(() => products.create("user1", { sku: "TL-1", name: "Hammer", categoryId: 1, basePrice: 24 }))).toEqual({});
  });

  it("need a SKU, name, category and base price", async () => {
    expect(Object.keys(await errorsOf(() => products.create("user1", { name: " " })))).toEqual(["sku", "name", "categoryId", "basePrice"]);
  });

  it.each([
    [0, "Must be greater than 0."],
    [1_000_000.01, "Must be at most 1000000."],
    [1.234, "Can have at most 2 decimals."],
  ])("take a base price of %s as a price", async (basePrice, message) => {
    expect((await errorsOf(() => products.update("user1", 1, { name: "Hammer", categoryId: 1, basePrice })))["basePrice"]).toEqual([message]);
  });

  it("take only letters, digits and dashes in the SKU", async () => {
    expect((await errorsOf(() => products.create("user1", { sku: "TL 1", name: "Hammer", categoryId: 1, basePrice: 24 })))["sku"]).toEqual([CodeMessage]);
  });
});

describe("customer requests", () => {
  it("take an optional group that must be an id", async () => {
    expect(await errorsOf(() => customers.create("user1", { number: "C-1", name: "Customer 001", customerGroupId: null }))).toEqual({});
    expect((await errorsOf(() => customers.create("user1", { number: "C-1", name: "Customer 001", customerGroupId: 0 })))["customerGroupId"]).toEqual([
      "Must be a positive number.",
    ]);
  });

  it("cannot ask for customers without a group within a group", async () => {
    expect(await errorsOf(() => customers.list({ customerGroupId: "1", hasGroup: "false" }))).toEqual({
      hasGroup: ["Cannot be false together with customerGroupId."],
    });
  });

  it("need the terms of a customer price", async () => {
    expect(Object.keys(await errorsOf(() => customerPrices.create("user1", {})))).toEqual(["customerId", "productId", "unitPrice", "validFrom"]);
  });

  it("cannot end a customer price before it starts", async () => {
    expect((await errorsOf(() => customerPrices.update("user1", 1, { unitPrice: 10, validFrom: day(5), validTo: day(4) })))["validTo"]).toEqual([
      "Must be on or after validFrom.",
    ]);
  });

  it("keep dates within sensible bounds", async () => {
    expect((await errorsOf(() => customerPrices.list({ validOn: "1999-12-31" })))["validOn"]).toEqual(["Must be between 2000-01-01 and 2100-12-31."]);
  });
});

describe("price list requests", () => {
  it("need a code, name and start", async () => {
    expect(Object.keys(await errorsOf(() => priceLists.create("user1", {})))).toEqual(["code", "name", "validFrom"]);
  });

  it("check volume breaks one by one", async () => {
    const errors = await errorsOf(() =>
      priceLists.setEntry("user1", 1, 1, {
        unitPrice: 10,
        breaks: [{ minQuantity: 1, unitPrice: 9 }, { unitPrice: 0 }, null],
      }),
    );
    expect(errors).toEqual({
      "breaks[0].minQuantity": ["Must be between 2 and 100000."],
      "breaks[1].minQuantity": ["Required."],
      "breaks[1].unitPrice": ["Must be greater than 0."],
      "breaks[2]": ["Required."],
    });
  });

  it("take at most ten breaks a price", async () => {
    const breaks = Array.from({ length: 11 }, (_, i) => ({ minQuantity: i + 2, unitPrice: 5 }));
    expect((await errorsOf(() => priceLists.setEntry("user1", 1, 1, { unitPrice: 10, breaks })))["breaks"]).toEqual(["Can have at most 10 items."]);
  });

  it("need the new end date to end a list", async () => {
    expect((await errorsOf(() => priceLists.end("user1", 1, {})))["validTo"]).toEqual(["Required."]);
  });

  it("need a code, name and start for a copy", async () => {
    expect(Object.keys(await errorsOf(() => priceLists.copy("user1", 1, {})))).toEqual(["code", "name", "validFrom"]);
  });

  it("cannot ask for general lists within a group", async () => {
    expect(await errorsOf(() => priceLists.list({ customerGroupId: "1", isGeneral: "true", status: "Gone" }))).toEqual({
      status: ["Must be one of: Draft, Active, Archived."],
      isGeneral: ["Cannot be true together with customerGroupId."],
    });
  });
});

describe("promotion requests", () => {
  it("pass when complete", async () => {
    expect(await errorsOf(() => promotions.create("user1", promotion()))).toEqual({});
  });

  it("need their terms", async () => {
    expect(Object.keys(await errorsOf(() => promotions.create("user1", {})))).toEqual(["code", "name", "discountType", "value", "startsOn", "endsOn", "target"]);
  });

  it("take a percentage of at most 100", async () => {
    expect((await errorsOf(() => promotions.create("user1", promotion({ value: 100.5 }))))["value"]).toEqual(["Must be at most 100."]);
  });

  it("take a fixed amount above 100", async () => {
    expect(await errorsOf(() => promotions.create("user1", promotion({ discountType: "FixedAmount", value: 150 })))).toEqual({});
  });

  it("run for at most 366 days", async () => {
    expect((await errorsOf(() => promotions.create("user1", promotion({ endsOn: day(366) }))))["endsOn"]).toEqual(["A promotion can run for at most 366 days."]);
  });

  it("cannot end before they start", async () => {
    expect((await errorsOf(() => promotions.update("user1", 1, promotion({ endsOn: day(-1) }))))["endsOn"]).toEqual(["Must be on or after startsOn."]);
  });

  it("name only the category for a category target", async () => {
    expect(await errorsOf(() => promotions.create("user1", promotion({ target: "Category", productIds: [1] })))).toEqual({
      categoryId: ["Required when the target is Category."],
      productIds: ["Must be empty when the target is Category."],
    });
  });

  it("name only products for a products target", async () => {
    expect(await errorsOf(() => promotions.create("user1", promotion({ target: "Products", categoryId: 1 })))).toEqual({
      productIds: ["Required when the target is Products."],
      categoryId: ["Must be empty when the target is Products."],
    });
  });

  it("name neither for all products", async () => {
    expect(await errorsOf(() => promotions.create("user1", promotion({ categoryId: 1, productIds: [1] })))).toEqual({
      categoryId: ["Must be empty when the target is AllProducts."],
      productIds: ["Must be empty when the target is AllProducts."],
    });
  });

  it("name products by positive id, once each", async () => {
    expect((await errorsOf(() => promotions.create("user1", promotion({ target: "Products", productIds: [0, 3] }))))["productIds"]).toEqual([
      "Must contain positive numbers.",
    ]);
    expect((await errorsOf(() => promotions.create("user1", promotion({ target: "Products", productIds: [3, 3] }))))["productIds"]).toEqual([
      "Must not repeat an item.",
    ]);
  });

  it("take a minimum quantity between 1 and 10000", async () => {
    expect((await errorsOf(() => promotions.create("user1", promotion({ minQuantity: 0 }))))["minQuantity"]).toEqual(["Must be between 1 and 10000."]);
  });

  it("limit the length of a cancellation reason", async () => {
    expect((await errorsOf(() => promotions.cancel("user1", 1, { reason: "x".repeat(501) })))["reason"]).toEqual(["Must be at most 500 characters."]);
    expect(await errorsOf(() => promotions.cancel("user1", 1, undefined))).toEqual({});
  });

  it("filter by known statuses and types", async () => {
    expect(await errorsOf(() => promotions.list({ status: "running", discountType: "fixedamount", runsOn: "2026-02-30" }))).toEqual({
      runsOn: ["Must be a date in the form yyyy-mm-dd."],
    });
  });
});

describe("quote requests", () => {
  it("need lines", async () => {
    expect(await errorsOf(() => quotes.quote({ lines: [] }))).toEqual({ lines: ["Required."] });
    expect(await errorsOf(() => quotes.quote({}))).toEqual({ lines: ["Required."] });
  });

  it("name each product one way, with a quantity", async () => {
    const errors = await errorsOf(() =>
      quotes.quote({
        lines: [{ productId: 1, sku: "TL-1", quantity: 1 }, { quantity: 1 }, { productId: 1 }, { sku: "TL-1", quantity: 100_001 }, null],
      }),
    );
    expect(errors).toEqual({
      "lines[0]": ["Give either productId or sku."],
      "lines[1]": ["Give either productId or sku."],
      "lines[2].quantity": ["Required."],
      "lines[3].quantity": ["Must be between 1 and 100000."],
      "lines[4]": ["Required."],
    });
  });

  it("have at most 100 lines", async () => {
    const lines = Array.from({ length: 101 }, (_, i) => ({ productId: i + 1, quantity: 1 }));
    expect(await errorsOf(() => quotes.quote({ lines }))).toEqual({ lines: ["Can have at most 100 items."] });
  });

  it("check the customer and quantity when pricing one product", async () => {
    expect(Object.keys(await errorsOf(() => quotes.priceProduct(1, { customerId: "-1", quantity: "0" })))).toEqual(["customerId", "quantity"]);
  });
});
