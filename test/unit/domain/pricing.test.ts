import { describe, expect, it } from "vitest";
import type { Product } from "../../../src/domain/catalogue/product.js";
import type { Customer } from "../../../src/domain/customers/customer.js";
import { ListPriceResolver, type ListPrice } from "../../../src/domain/pricing/list-price-resolver.js";
import { PricingContext } from "../../../src/domain/pricing/pricing-context.js";
import { PromotionSelector } from "../../../src/domain/pricing/promotion-selector.js";
import { QuoteCalculator } from "../../../src/domain/pricing/quote-calculator.js";
import type { RuleDecision } from "../../../src/domain/pricing/rule-decision.js";
import type { Promotion } from "../../../src/domain/promotions/promotion.js";
import {
  activeList,
  codeOf,
  context,
  customer,
  customerPrice,
  day,
  draftPromotion,
  from,
  group,
  Now,
  product,
  published,
  ruleError,
  Safety,
  terms,
  Today,
  Tools,
  Trade,
  Wholesale,
} from "../support/test-data.js";

describe("the list price", () => {
  const drill = product(2, 129, Tools, "TL-DRILL");
  const tradeGroup = group(Trade, "TRADE");
  const tradeCustomer = customer(4, Trade);
  const general = () => activeList(1, "GEN", { prices: [[drill, 119]] });

  function resolve(parts: Partial<PricingContext>): { price: ListPrice; decisions: RuleDecision[] } {
    const decisions: RuleDecision[] = [];
    return { price: ListPriceResolver.resolve(context(parts), drill, decisions), decisions };
  }

  it("comes from the customer price before every price list", () => {
    const { price, decisions } = resolve({
      customer: tradeCustomer,
      group: tradeGroup,
      customerPrices: [customerPrice(1, tradeCustomer, drill, 99)],
      groupList: activeList(2, "TRADE", { groupId: Trade, prices: [[drill, 110]] }),
      generalList: general(),
    });
    expect([price.source, price.unitPrice]).toEqual(["CustomerPrice", 99]);
    expect(decisions.map((d) => [d.rule, d.applied])).toEqual([
      ["CustomerPrice", true],
      ["GroupPriceList", false],
      ["GeneralPriceList", false],
      ["BasePrice", false],
    ]);
    expect(decisions[0]?.reason).toBe(
      "Price agreed with customer C-004 from 2026-02-14 with no end date. Customer prices take precedence over every price list and are net, so no volume break or promotion applies.",
    );
    expect(decisions[1]?.reason).toBe("Price list TRADE has 110.00, but the customer price takes precedence over the price list of customer group TRADE.");
  });

  it("ignores a customer price outside its period", () => {
    const expired = customerPrice(1, tradeCustomer, drill, 99, -60, -1);
    const { price, decisions } = resolve({ customer: tradeCustomer, group: tradeGroup, customerPrices: [expired], generalList: general() });
    expect(price.source).toBe("GeneralPriceList");
    expect(decisions.some((d) => d.rule === "CustomerPrice")).toBe(false);
  });

  it("ignores another customer's price", () => {
    const other = customerPrice(1, customer(9), drill, 50);
    const { price } = resolve({ customer: tradeCustomer, group: tradeGroup, customerPrices: [other] });
    expect([price.source, price.unitPrice]).toEqual(["BasePrice", 129]);
  });

  it("takes the group list before the general list", () => {
    const trade = activeList(2, "TRADE", { groupId: Trade, prices: [[drill, 110, [from(5, 104)]]] });
    const { price, decisions } = resolve({ customer: tradeCustomer, group: tradeGroup, groupList: trade, generalList: general() });
    expect([price.source, price.unitPrice]).toEqual(["GroupPriceList", 110]);
    expect(price.list).toBe(trade);
    expect(price.entry?.breaks[0]?.unitPrice).toBe(104);
    expect(decisions[0]?.reason).toBe("Price from price list TRADE, the price list of customer group TRADE, which applies from 2026-02-14 with no end date.");
    expect(decisions[1]?.reason).toBe("Price list GEN has 119.00, but the customer group's price list takes precedence over the general price list.");
  });

  it("falls back to the general list for a product missing from the group list", () => {
    const trade = activeList(2, "TRADE", { groupId: Trade, prices: [[product(9), 5]] });
    const { price, decisions } = resolve({ customer: tradeCustomer, group: tradeGroup, groupList: trade, generalList: general() });
    expect([price.source, price.unitPrice]).toEqual(["GeneralPriceList", 119]);
    expect(decisions[0]).toMatchObject({ applied: false, reason: "Price list TRADE, the price list of customer group TRADE, has no price for TL-DRILL." });
  });

  it("mentions a group without a list in force", () => {
    const { decisions } = resolve({ customer: tradeCustomer, group: tradeGroup, generalList: general() });
    expect(decisions[0]).toEqual({
      rule: "GroupPriceList",
      ruleId: Trade,
      reference: "TRADE",
      applied: false,
      reason: "No price list for customer group TRADE is in force on 2026-03-16.",
      unitPrice: null,
    });
  });

  it("falls back to the base price last", () => {
    const { price, decisions } = resolve({ generalList: activeList(1, "GEN", { prices: [[product(9), 5]] }) });
    expect([price.source, price.unitPrice, price.entry]).toEqual(["BasePrice", 129, null]);
    expect(decisions.at(-1)).toEqual({
      rule: "BasePrice",
      ruleId: drill.id,
      reference: "TL-DRILL",
      applied: true,
      reason: "No customer price or price list has a price for this product, so its base price applies.",
      unitPrice: 129,
    });
  });

  it("only looks at the general list and base price without a customer", () => {
    const { price, decisions } = resolve({ generalList: general() });
    expect(price.unitPrice).toBe(119);
    expect(decisions.map((d) => d.rule)).toEqual(["GeneralPriceList", "BasePrice"]);
    expect(decisions[1]?.reason).toBe("The base price of 129.00 is only used when nothing else has a price; the general price list takes precedence.");
  });

  it("skips the group step for a customer without a group", () => {
    const { decisions } = resolve({ customer: customer(3), generalList: general() });
    expect(decisions.some((d) => d.rule === "GroupPriceList")).toBe(false);
  });

  it("gives the unit price on applied decisions only", () => {
    const { decisions } = resolve({ generalList: general() });
    expect(decisions[0]?.unitPrice).toBe(119);
    expect(decisions[1]?.unitPrice).toBeNull();
  });
});

describe("promotions on a line", () => {
  const gloves = product(8, 7.2, Safety, "SF-GLOVES");
  const fromList: ListPrice = { source: "GeneralPriceList", unitPrice: 10, list: null, entry: null };

  function apply(unitPrice: number, promotions: Promotion[], options: { quantity?: number; buyer?: Customer; listPrice?: ListPrice } = {}) {
    const decisions: RuleDecision[] = [];
    const net = PromotionSelector.apply(
      context({ customer: options.buyer ?? null, promotions }),
      gloves,
      options.quantity ?? 1,
      options.listPrice ?? fromList,
      unitPrice,
      decisions,
    );
    return { net, decisions };
  }

  const percent = (id: number, value: number, extra: { isExclusive?: boolean; customerGroupId?: number; minQuantity?: number } = {}) =>
    published(id, `PCT-${id}`, terms({ discountType: "Percentage", value, ...extra }));
  const amount = (id: number, value: number, isExclusive = false) => published(id, `AMT-${id}`, terms({ discountType: "FixedAmount", value, isExclusive }));
  const reasonOf = (decisions: RuleDecision[], reference: string) => decisions.find((d) => d.reference === reference)?.reason;
  const appliedOnly = (decisions: RuleDecision[]) => decisions.filter((d) => d.applied);

  it("leave the price alone when there are none", () => {
    expect(apply(10, [])).toEqual({ net: 10, decisions: [] });
  });

  it("do not mention promotions for other products", () => {
    const elsewhere = published(1, "TOOLS", terms({ target: "Category", categoryId: Tools }));
    expect(apply(10, [elsewhere])).toEqual({ net: 10, decisions: [] });
  });

  it("stack percentages first, then fixed amounts, when combinable", () => {
    const { net, decisions } = apply(10, [amount(1, 1), percent(2, 10), percent(3, 20)]);
    // 10.00 less 20% is 8.00, less 10% is 7.20, less 1.00 is 6.20.
    expect(net).toBe(6.2);
    expect(decisions.map((d) => d.reference)).toEqual(["PCT-3", "PCT-2", "AMT-1"]);
    expect(decisions.map((d) => d.unitPrice)).toEqual([8, 7.2, 6.2]);
    expect(decisions[1]?.reason).toBe("Promotion PCT-2: 10% off, all products, 2026-03-15 to 2026-03-26. Combinable with other promotions: 0.80 off 8.00.");
  });

  it("let an exclusive promotion win when it gives more than the combinable ones together", () => {
    const { net, decisions } = apply(6.8, [amount(1, 0.5), percent(2, 15, { isExclusive: true })]);
    expect(net).toBe(5.78);
    expect(appliedOnly(decisions)).toEqual([
      {
        rule: "Promotion",
        ruleId: 2,
        reference: "PCT-2",
        applied: true,
        reason: "Promotion PCT-2: 15% off, all products, 2026-03-15 to 2026-03-26. Exclusive, so it applies on its own: 1.02 off 6.80.",
        unitPrice: 5.78,
      },
    ]);
    expect(reasonOf(decisions, "AMT-1")).toBe(
      "Exclusive promotion PCT-2 takes 1.02 off each unit, more than the 0.50 the combinable promotions give together, and cannot be combined with them.",
    );
  });

  it("keep the combinable ones when they give more together", () => {
    const { net, decisions } = apply(100, [percent(1, 10), amount(2, 5, true)]);
    expect(net).toBe(90);
    expect(reasonOf(decisions, "AMT-2")).toBe(
      "Exclusive promotion AMT-2 would take 5.00 off each unit; the combinable promotions take 10.00 together, at least as much, so they are used instead.",
    );
  });

  it("keep the combinable ones on a tie", () => {
    const { net, decisions } = apply(50, [percent(1, 10), amount(2, 5, true)]);
    expect(net).toBe(45);
    expect(appliedOnly(decisions).map((d) => d.reference)).toEqual(["PCT-1"]);
  });

  it("let the largest of several exclusive discounts win", () => {
    const { net, decisions } = apply(20, [percent(1, 10, { isExclusive: true }), amount(2, 3, true)]);
    expect(net).toBe(17);
    expect(appliedOnly(decisions).map((d) => d.reference)).toEqual(["AMT-2"]);
    expect(reasonOf(decisions, "PCT-1")).toBe("Only one exclusive promotion applies; AMT-2 takes 3.00 off each unit against 2.00 for this one.");
  });

  it("let the older of two equal exclusive promotions win", () => {
    const { decisions } = apply(20, [amount(5, 2, true), percent(3, 10, { isExclusive: true })]);
    expect(appliedOnly(decisions).map((d) => d.reference)).toEqual(["PCT-3"]);
    expect(reasonOf(decisions, "AMT-5")).toBe("Only one exclusive promotion applies; PCT-3 takes as much off and was set up first.");
  });

  it("skip a group promotion for customers outside the group", () => {
    const { net, decisions } = apply(10, [percent(1, 10, { customerGroupId: Trade })], { buyer: customer(1, Wholesale) });
    expect(net).toBe(10);
    expect(decisions.map((d) => d.reason)).toEqual(["Promotion PCT-1 is only for customer group TRADE."]);
  });

  it("apply a group promotion to customers in the group", () => {
    expect(apply(10, [percent(1, 10, { customerGroupId: Trade })], { buyer: customer(1, Trade) }).net).toBe(9);
  });

  it("need the minimum quantity on the line", () => {
    const bulk = percent(1, 8, { minQuantity: 200 });
    expect(apply(10, [bulk], { quantity: 199 }).decisions.map((d) => d.reason)).toEqual([
      "Promotion PCT-1 needs at least 200 units on the line; this line has 199.",
    ]);
    expect(apply(10, [bulk], { quantity: 200 }).net).toBe(9.2);
  });

  it("explain promotions outside their dates, drafts and cancelled ones", () => {
    const future = published(1, "FUTURE", terms({ starts: 5, ends: 10 }));
    const draft = draftPromotion(2, "DRAFT", terms());
    const cancelled = published(3, "GONE", terms());
    cancelled.cancel("user1", null, Now);
    const { net, decisions } = apply(10, [future, draft, cancelled]);
    expect(net).toBe(10);
    expect(decisions.map((d) => d.reason)).toEqual([
      "Promotion FUTURE runs from 2026-03-21 to 2026-03-26, not on 2026-03-16.",
      "Promotion DRAFT is a draft and has not been published.",
      "Promotion GONE was cancelled.",
    ]);
  });

  it("do not apply to a net customer price", () => {
    const agreed: ListPrice = { source: "CustomerPrice", unitPrice: 9, list: null, entry: null };
    const { net, decisions } = apply(9, [percent(1, 50)], { listPrice: agreed });
    expect(net).toBe(9);
    expect(decisions.map((d) => d.reason)).toEqual(["The line is priced at the customer's agreed price, which is net, so promotions do not apply."]);
  });

  it("stop stacking at zero", () => {
    const { net, decisions } = apply(3, [amount(1, 2), amount(2, 2), amount(3, 2)]);
    expect(net).toBe(0);
    expect(decisions.map((d) => d.applied)).toEqual([true, true, false]);
    expect(decisions[2]?.reason).toBe("The unit price is already 0.00, so there is nothing left to take off.");
  });

  it("name the category, group and minimum quantity in the explanation", () => {
    const promotion = published(1, "SAFE", terms({ target: "Category", categoryId: Safety, customerGroupId: Trade, minQuantity: 2 }));
    const { decisions } = apply(10, [promotion], { quantity: 2, buyer: customer(1, Trade) });
    expect(decisions[0]?.reason).toMatch(/^Promotion SAFE: 10% off, category SAFETY, customer group TRADE only, from 2 units, 2026-03-15 to 2026-03-26\./);
  });

  it("call a selected-products promotion just that", () => {
    const promotion = published(1, "GLOVES", terms({ discountType: "FixedAmount", value: 0.5, target: "Products", productIds: [gloves.id] }));
    expect(apply(6.8, [promotion]).decisions[0]?.reason).toBe(
      "Promotion GLOVES: 0.50 off each unit, selected products, 2026-03-15 to 2026-03-26. Combinable with other promotions: 0.50 off 6.80.",
    );
  });

  it("find no reason to skip an eligible promotion", () => {
    expect(PromotionSelector.ineligibility(percent(1, 10), context(), 1)).toBeNull();
  });
});

describe("a quote", () => {
  const hammer = product(1, 24, Tools, "TL-HAMMER");
  const drill = product(2, 129, Tools, "TL-DRILL");
  const gloves = product(8, 7.2, Safety, "SF-GLOVES");
  const general = activeList(1, "GEN", {
    prices: [
      [hammer, 22, [from(10, 20), from(50, 18.5)]],
      [drill, 119, [from(5, 112)]],
      [gloves, 6.8],
    ],
  });
  const toolsSale = published(1, "SPRING-TOOLS", terms({ target: "Category", categoryId: Tools, starts: -7, ends: 21 }));
  const line = (parts: Partial<PricingContext>, item: Product, quantity: number) => QuoteCalculator.priceLine(context(parts), { product: item, quantity }, 1);

  it("prices each line by list price, then volume break, then promotion", () => {
    const priced = line({ generalList: general, promotions: [toolsSale] }, hammer, 12);
    expect([priced.priceSource, priced.listUnitPrice, priced.unitPrice, priced.netUnitPrice]).toEqual(["GeneralPriceList", 22, 20, 18]);
    expect([priced.grossAmount, priced.discountAmount, priced.netAmount]).toEqual([264, 48, 216]);
    expect(priced.summary).toBe("GEN 22.00, then GEN from 10 20.00, then SPRING-TOOLS 18.00");
  });

  it("points out the next volume break", () => {
    const next = line({ generalList: general }, hammer, 12).rules.filter((r) => r.rule === "VolumeBreak" && !r.applied);
    expect(next).toEqual([
      { rule: "VolumeBreak", ruleId: 1, reference: "GEN from 50", applied: false, reason: "From 50 units the price would be 18.50; the line has 12.", unitPrice: null },
    ]);
  });

  it("says what an applied volume break replaced", () => {
    const rules = line({ generalList: general }, drill, 5).rules.filter((r) => r.rule === "VolumeBreak");
    expect(rules.map((r) => [r.applied, r.reason])).toEqual([[true, "From 5 units price list GEN has 112.00 instead of 119.00; the line has 5."]]);
  });

  it("has no volume break step for a price without breaks", () => {
    const priced = line({ generalList: general }, gloves, 500);
    expect(priced.rules.some((r) => r.rule === "VolumeBreak")).toBe(false);
    expect(priced.unitPrice).toBe(6.8);
  });

  it("keeps a customer price net", () => {
    const buyer = customer(4, Trade);
    const priced = line(
      { customer: buyer, group: group(Trade, "TRADE"), customerPrices: [customerPrice(1, buyer, drill, 99)], generalList: general, promotions: [toolsSale] },
      drill,
      6,
    );
    expect([priced.priceSource, priced.listUnitPrice, priced.unitPrice, priced.netUnitPrice, priced.discountAmount]).toEqual(["CustomerPrice", 99, 99, 99, 0]);
    expect(priced.summary).toBe("C-004 99.00");
  });

  it("adds up its lines", () => {
    const basket = QuoteCalculator.quote(context({ generalList: general, promotions: [toolsSale] }), [
      { product: hammer, quantity: 12 },
      { product: gloves, quantity: 2 },
      { product: drill, quantity: 1 },
    ]);
    expect(basket.lines.map((l) => l.lineNumber)).toEqual([1, 2, 3]);
    expect(basket.quantity).toBe(15);
    expect(basket.grossTotal).toBe(396.6);
    expect(basket.netTotal).toBe(336.7);
    expect(basket.discountTotal).toBe(59.9);
    expect(basket.date).toBe(Today);
  });

  it("is refused for an empty basket or more than 100 lines", () => {
    const error = ruleError(() => QuoteCalculator.quote(context(), []));
    expect(error.code).toBe("invalid_basket");
    expect(error.message).toBe("A basket has between 1 and 100 lines.");
    const lines = Array.from({ length: 101 }, (_, i) => ({ product: product(i + 1), quantity: 1 }));
    expect(codeOf(() => QuoteCalculator.quote(context(), lines))).toBe("invalid_basket");
  });

  it("has each product on one line only", () => {
    const error = ruleError(() =>
      QuoteCalculator.quote(context(), [
        { product: hammer, quantity: 1 },
        { product: drill, quantity: 1 },
        { product: hammer, quantity: 2 },
      ]),
    );
    expect(error.code).toBe("duplicate_product");
    expect(error.message).toBe("Product TL-HAMMER is on more than one line; put the whole quantity on one line.");
  });

  it("is refused for an inactive customer or product", () => {
    const former = customer(6);
    former.deactivate();
    expect(codeOf(() => QuoteCalculator.quote(context({ customer: former }), [{ product: hammer, quantity: 1 }]))).toBe("customer_inactive");
    const plane = product(5, 35);
    plane.deactivate();
    expect(codeOf(() => QuoteCalculator.quote(context(), [{ product: plane, quantity: 1 }]))).toBe("product_inactive");
  });

  it.each([0, 100_001])("needs a quantity between 1 and 100000, not %s", (quantity) => {
    expect(codeOf(() => line({}, hammer, quantity))).toBe("out_of_range");
  });

  it("uses what applies on another date", () => {
    const priced = line({ generalList: general, promotions: [toolsSale], date: day(30) }, hammer, 1);
    expect(priced.netUnitPrice).toBe(22);
    expect(priced.rules.find((r) => r.rule === "Promotion")?.reason).toBe("Promotion SPRING-TOOLS runs from 2026-03-09 to 2026-04-06, not on 2026-04-15.");
  });

  it("lists every rule it looked at, applied or not", () => {
    const priced = line({ generalList: general, promotions: [toolsSale] }, hammer, 1);
    expect(priced.rules.filter((r) => r.applied).map((r) => r.rule)).toEqual(["GeneralPriceList", "Promotion"]);
    expect(priced.rules).toHaveLength(4);
  });

  it("can be priced without a customer", () => {
    const anonymous = PricingContext.anonymous(Today, general, [toolsSale]);
    const priced = QuoteCalculator.priceLine(anonymous, { product: hammer, quantity: 1 }, 1);
    expect(anonymous.customer).toBeNull();
    expect(priced.netUnitPrice).toBe(19.8);
    expect(PricingContext.categoryCode(anonymous, 1)).toBe("1");
    expect(PricingContext.groupCode(anonymous, Trade)).toBe(String(Trade));
  });
});
