import { describe, expect, it } from "vitest";
import { Category } from "../../../src/domain/catalogue/category.js";
import { Product } from "../../../src/domain/catalogue/product.js";
import { CustomerPrice } from "../../../src/domain/customers/customer-price.js";
import { codeOf, customer, customerPrice, day, group, Now, period, product, ruleError, Today, Tools, Trade, Wholesale } from "../support/test-data.js";

describe("products", () => {
  it("trim and upper-case the SKU", () => {
    const hammer = Product.create("  tl-hammer ", { name: "Hammer", categoryId: Tools, basePrice: 24 }, Now);
    expect(hammer.sku).toBe("TL-HAMMER");
    expect(hammer.isActive).toBe(true);
  });

  it("only take letters, digits and dashes in the SKU", () => {
    expect(codeOf(() => Product.create("TL HAMMER", { name: "Hammer", categoryId: Tools, basePrice: 24 }, Now))).toBe("invalid_code");
  });

  it("check the base price on update", () => {
    const item = product(1);
    expect(codeOf(() => item.update({ name: "Hammer", categoryId: Tools, basePrice: 0 }))).toBe("invalid_price");
    expect(item.basePrice).toBe(10);
  });

  it("cannot be priced while inactive", () => {
    const item = product(1);
    item.deactivate();
    const error = ruleError(() => item.ensureActive());
    expect(error.code).toBe("product_inactive");
    expect(error.message).toBe("Product P-1 is inactive and cannot be priced.");
  });

  it("refuse to be activated or deactivated twice", () => {
    const item = product(1);
    expect(codeOf(() => item.activate())).toBe("product_already_active");
    item.deactivate();
    expect(codeOf(() => item.deactivate())).toBe("product_already_inactive");
  });
});

describe("customers", () => {
  it("can move between groups and leave them", () => {
    const buyer = customer(1, Trade);
    buyer.update("Customer 001", Wholesale);
    expect(buyer.customerGroupId).toBe(Wholesale);
    buyer.update("Customer 001", null);
    expect(buyer.customerGroupId).toBeNull();
  });

  it("cannot be quoted while inactive", () => {
    const buyer = customer(1);
    buyer.deactivate();
    expect(codeOf(() => buyer.ensureActive())).toBe("customer_inactive");
    expect(codeOf(() => buyer.deactivate())).toBe("customer_already_inactive");
    buyer.activate();
    expect(codeOf(() => buyer.activate())).toBe("customer_already_active");
  });

  it("keep the code of groups and categories when renamed", () => {
    const trade = group(1, "trade");
    const tools = Category.create("tools", "Tools", Now);
    trade.rename("Trade customers");
    tools.rename("Hand tools");
    expect([trade.code, trade.name]).toEqual(["TRADE", "Trade customers"]);
    expect([tools.code, tools.name]).toEqual(["TOOLS", "Hand tools"]);
  });
});

describe("customer prices", () => {
  const buyer = customer(1);
  const drill = product(2, 129);

  it("cannot overlap another price for the same customer and product", () => {
    const existing = customerPrice(1, buyer, drill, 99, -30, 30);
    const error = ruleError(() => CustomerPrice.create(buyer.id, drill.id, 95, period(30), [existing], Now));
    expect(error.code).toBe("customer_price_overlap");
    expect(error.message).toBe("Customer price 1 for the same customer and product already applies from 2026-02-14 to 2026-04-15.");
  });

  it("may start the day after the previous one ends", () => {
    const existing = customerPrice(1, buyer, drill, 99, -30, 30);
    const next = CustomerPrice.create(buyer.id, drill.id, 95, period(31), [existing], Now);
    expect(next.validFrom).toBe(day(31));
    expect(next.validTo).toBeNull();
  });

  it("ignore prices for other customers or products", () => {
    const otherCustomer = customerPrice(1, customer(9), drill, 99);
    const otherProduct = customerPrice(2, buyer, product(9), 99);
    expect(CustomerPrice.create(buyer.id, drill.id, 95, period(-30), [otherCustomer, otherProduct], Now).unitPrice).toBe(95);
  });

  it("do not clash with themselves when changed", () => {
    const agreed = customerPrice(1, buyer, drill, 99, -30, 30);
    const loadedCopy = customerPrice(1, buyer, drill, 99, -30, 30);
    agreed.change(97, period(-30, 60), [loadedCopy]);
    expect([agreed.unitPrice, agreed.validTo]).toEqual([97, day(60)]);
  });

  it("are checked against each other before they are saved", () => {
    const first = CustomerPrice.create(buyer.id, drill.id, 99, period(0, 10), [], Now);
    expect(codeOf(() => CustomerPrice.create(buyer.id, drill.id, 98, period(5, 15), [first], Now))).toBe("customer_price_overlap");
  });

  it("apply within their period only", () => {
    const agreed = customerPrice(1, buyer, drill, 99, -5, 5);
    expect(agreed.isValidOn(Today)).toBe(true);
    expect(agreed.isValidOn(day(5))).toBe(true);
    expect(agreed.isValidOn(day(6))).toBe(false);
  });

  it("need a valid unit price", () => {
    expect(codeOf(() => CustomerPrice.create(buyer.id, drill.id, 0.001, period(0), [], Now))).toBe("invalid_price");
  });
});
