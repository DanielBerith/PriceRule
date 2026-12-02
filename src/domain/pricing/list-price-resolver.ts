import type { Product } from "../catalogue/product.js";
import { Money } from "../common/money.js";
import type { PriceList, PriceListEntry } from "../price-lists/price-list.js";
import type { PricingContext } from "./pricing-context.js";
import { RuleDecision, type PricingRule } from "./rule-decision.js";

/** The starting price of a line, where it came from, and the price list entry behind it, if any. */
export interface ListPrice {
  source: PricingRule;
  unitPrice: number;
  list: PriceList | null;
  entry: PriceListEntry | null;
}

/** Customer prices are net: no volume break or promotion applies after them. */
export function isNet(price: ListPrice): boolean {
  return price.source === "CustomerPrice";
}

/**
 * Chooses the starting price by precedence: the customer's agreed price, the price list of the customer's group, the
 * general price list, then the product's base price. Every candidate is recorded with the reason it was or was not used.
 */
export const ListPriceResolver = {
  resolve(context: PricingContext, product: Product, decisions: RuleDecision[]): ListPrice {
    let chosen: ListPrice | null = null;
    const customer = context.customer;
    const customerPrice = customer
      ? context.customerPrices.find((p) => p.customerId === customer.id && p.productId === product.id && p.isValidOn(context.date))
      : undefined;
    if (customer && customerPrice) {
      chosen = { source: "CustomerPrice", unitPrice: customerPrice.unitPrice, list: null, entry: null };
      decisions.push(
        RuleDecision.use(
          "CustomerPrice",
          customerPrice.id,
          customer.number,
          customerPrice.unitPrice,
          `Price agreed with customer ${customer.number} ${customerPrice.period}. Customer prices take precedence over every price list and are net, so no volume break or promotion applies.`,
        ),
      );
    }
    const group = context.group;
    if (group) {
      if (!context.groupList) {
        decisions.push(RuleDecision.skip("GroupPriceList", group.id, group.code, `No price list for customer group ${group.code} is in force on ${context.date}.`));
      } else {
        chosen = consider("GroupPriceList", context.groupList, product, chosen, decisions, `the price list of customer group ${group.code}`);
      }
    }
    if (context.generalList) {
      chosen = consider("GeneralPriceList", context.generalList, product, chosen, decisions, "the general price list");
    }
    if (!chosen) {
      decisions.push(
        RuleDecision.use(
          "BasePrice",
          product.id,
          product.sku,
          product.basePrice,
          "No customer price or price list has a price for this product, so its base price applies.",
        ),
      );
      return { source: "BasePrice", unitPrice: product.basePrice, list: null, entry: null };
    }
    decisions.push(
      RuleDecision.skip(
        "BasePrice",
        product.id,
        product.sku,
        `The base price of ${Money.format(product.basePrice)} is only used when nothing else has a price; ${describeSource(chosen.source)} takes precedence.`,
      ),
    );
    return chosen;
  },
};

function consider(rule: PricingRule, list: PriceList, product: Product, chosen: ListPrice | null, decisions: RuleDecision[], description: string): ListPrice | null {
  const entry = list.entryFor(product.id);
  if (!entry) {
    decisions.push(RuleDecision.skip(rule, list.id, list.code, `Price list ${list.code}, ${description}, has no price for ${product.sku}.`));
    return chosen;
  }
  if (chosen) {
    decisions.push(
      RuleDecision.skip(
        rule,
        list.id,
        list.code,
        `Price list ${list.code} has ${Money.format(entry.unitPrice)}, but ${describeSource(chosen.source)} takes precedence over ${description}.`,
      ),
    );
    return chosen;
  }
  decisions.push(RuleDecision.use(rule, list.id, list.code, entry.unitPrice, `Price from price list ${list.code}, ${description}, which applies ${list.period}.`));
  return { source: rule, unitPrice: entry.unitPrice, list, entry };
}

export function describeSource(source: PricingRule): string {
  switch (source) {
    case "CustomerPrice":
      return "the customer price";
    case "GroupPriceList":
      return "the customer group's price list";
    case "GeneralPriceList":
      return "the general price list";
    default:
      return "the base price";
  }
}
