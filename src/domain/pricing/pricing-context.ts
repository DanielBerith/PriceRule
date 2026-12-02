import type { DateOnly } from "../common/dates.js";
import type { Customer } from "../customers/customer.js";
import type { CustomerGroup } from "../customers/customer-group.js";
import type { CustomerPrice } from "../customers/customer-price.js";
import type { PriceList } from "../price-lists/price-list.js";
import type { Promotion } from "../promotions/promotion.js";

/**
 * Everything a quote needs for one customer on one date. Without a customer only the general price list, base
 * prices and promotions open to every customer are used. The codes name groups and categories in explanations.
 */
export interface PricingContext {
  date: DateOnly;
  customer: Customer | null;
  group: CustomerGroup | null;
  customerPrices: readonly CustomerPrice[];
  groupList: PriceList | null;
  generalList: PriceList | null;
  promotions: readonly Promotion[];
  groupCodes: ReadonlyMap<number, string>;
  categoryCodes: ReadonlyMap<number, string>;
}

export const PricingContext = {
  anonymous(date: DateOnly, generalList: PriceList | null, promotions: readonly Promotion[]): PricingContext {
    return { date, customer: null, group: null, customerPrices: [], groupList: null, generalList, promotions, groupCodes: new Map(), categoryCodes: new Map() };
  },

  groupCode(context: PricingContext, groupId: number): string {
    return context.groupCodes.get(groupId) ?? String(groupId);
  },

  categoryCode(context: PricingContext, categoryId: number): string {
    return context.categoryCodes.get(categoryId) ?? String(categoryId);
  },
};
