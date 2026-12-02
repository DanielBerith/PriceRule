import { expect } from "vitest";
import { Product } from "../../../src/domain/catalogue/product.js";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { ValidityPeriod } from "../../../src/domain/common/validity-period.js";
import { Customer } from "../../../src/domain/customers/customer.js";
import { CustomerGroup } from "../../../src/domain/customers/customer-group.js";
import { CustomerPrice } from "../../../src/domain/customers/customer-price.js";
import { PriceList } from "../../../src/domain/price-lists/price-list.js";
import type { VolumeBreak } from "../../../src/domain/price-lists/volume-breaks.js";
import type { PricingContext } from "../../../src/domain/pricing/pricing-context.js";
import { Promotion, type PromotionTerms } from "../../../src/domain/promotions/promotion.js";

/** The clock stands at Monday 16 March 2026, 09:00 UTC. */
export const Today: DateOnly = "2026-03-16";
export const Now = new Date("2026-03-16T09:00:00Z");
export const Tools = 1;
export const Safety = 2;
export const Trade = 10;
export const Wholesale = 11;

export function day(offset: number): DateOnly {
  return addDays(Today, offset);
}

export function period(from: number, to: number | null = null): ValidityPeriod {
  return new ValidityPeriod(day(from), to === null ? null : day(to));
}

export function product(id: number, basePrice = 10, categoryId = Tools, sku?: string): Product {
  const item = Product.create(sku ?? `P-${id}`, { name: `Product ${id}`, categoryId, basePrice }, Now);
  item.assignId(id);
  return item;
}

export function customer(id: number, groupId: number | null = null): Customer {
  const label = String(id).padStart(3, "0");
  const item = Customer.create(`C-${label}`, `Customer ${label}`, groupId, Now);
  item.assignId(id);
  return item;
}

export function group(id: number, code: string): CustomerGroup {
  const item = CustomerGroup.create(code, `Group ${code}`, Now);
  item.assignId(id);
  return item;
}

export function customerPrice(id: number, owner: Customer, item: Product, unitPrice: number, from = -30, to: number | null = null): CustomerPrice {
  const agreed = CustomerPrice.create(owner.id, item.id, unitPrice, period(from, to), [], Now);
  agreed.assignId(id);
  return agreed;
}

export type PriceSpec = [item: Product, unitPrice: number, breaks?: VolumeBreak[]];

export interface ListOptions {
  groupId?: number | null;
  from?: number;
  to?: number | null;
  prices?: PriceSpec[];
}

export function draftList(id: number, code: string, options: ListOptions = {}): PriceList {
  const list = PriceList.create(code, `List ${code}`, options.groupId ?? null, period(options.from ?? -30, options.to ?? null), Now);
  list.assignId(id);
  for (const [item, unitPrice, breaks = []] of options.prices ?? []) {
    list.setEntry(item.id, unitPrice, breaks);
  }
  return list;
}

/** An active price list with the given prices, its events already dispatched. */
export function activeList(id: number, code: string, options: ListOptions = {}): PriceList {
  const list = draftList(id, code, options);
  list.activate([], Today, "user1", Now);
  list.clearEvents();
  return list;
}

export function from(minQuantity: number, unitPrice: number): VolumeBreak {
  return { minQuantity, unitPrice };
}

export function terms(overrides: Partial<Omit<PromotionTerms, "startsOn" | "endsOn">> & { starts?: number; ends?: number } = {}): PromotionTerms {
  const { starts = -1, ends = 10, ...rest } = overrides;
  return {
    name: "Promotion",
    discountType: "Percentage",
    value: 10,
    startsOn: day(starts),
    endsOn: day(ends),
    isExclusive: false,
    target: "AllProducts",
    categoryId: null,
    productIds: [],
    customerGroupId: null,
    minQuantity: 1,
    ...rest,
  };
}

export function draftPromotion(id: number, code: string, promotionTerms: PromotionTerms): Promotion {
  const promotion = Promotion.create(code, promotionTerms, Now);
  promotion.assignId(id);
  return promotion;
}

/** A published promotion: running when it has started, otherwise scheduled; its events already dispatched. */
export function published(id: number, code: string, promotionTerms: PromotionTerms): Promotion {
  const promotion = draftPromotion(id, code, promotionTerms);
  promotion.activate(promotionTerms.startsOn > Today ? Today : promotionTerms.startsOn, "user1", Now);
  promotion.clearEvents();
  return promotion;
}

export function context(parts: Partial<PricingContext> = {}): PricingContext {
  return {
    date: Today,
    customer: null,
    group: null,
    customerPrices: [],
    groupList: null,
    generalList: null,
    promotions: [],
    groupCodes: new Map([
      [Trade, "TRADE"],
      [Wholesale, "WHOLESALE"],
    ]),
    categoryCodes: new Map([
      [Tools, "TOOLS"],
      [Safety, "SAFETY"],
    ]),
    ...parts,
  };
}

/** The rule error code an action raises. */
export function codeOf(action: () => unknown): string {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return (error as BusinessRuleError).code;
  }
  throw new Error("Expected a business rule error.");
}

/** The rule error an action raises, for checking its code and message. */
export function ruleError(action: () => unknown): BusinessRuleError {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return error as BusinessRuleError;
  }
  throw new Error("Expected a business rule error.");
}
