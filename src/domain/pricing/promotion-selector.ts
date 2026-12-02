import type { Product } from "../catalogue/product.js";
import { Money } from "../common/money.js";
import type { Promotion } from "../promotions/promotion.js";
import { isNet, type ListPrice } from "./list-price-resolver.js";
import { PricingContext } from "./pricing-context.js";
import { RuleDecision } from "./rule-decision.js";

interface StackStep {
  promotion: Promotion;
  before: number;
  discount: number;
  after: number;
}

/**
 * Combinable promotions stack: percentages first, largest first, each on the price left by the one before, then
 * fixed amounts. An exclusive promotion applies on its own, and only when it gives more than the combinable ones
 * together; of several exclusive promotions the largest discount wins, the oldest on a tie.
 */
export const PromotionSelector = {
  apply(context: PricingContext, product: Product, quantity: number, listPrice: ListPrice, unitPrice: number, decisions: RuleDecision[]): number {
    const candidates = context.promotions.filter((p) => p.targets(product.id, product.categoryId)).sort((a, b) => a.id - b.id);
    if (isNet(listPrice)) {
      for (const promotion of candidates) {
        decisions.push(skip(promotion, "The line is priced at the customer's agreed price, which is net, so promotions do not apply."));
      }
      return unitPrice;
    }

    const eligible: Promotion[] = [];
    for (const promotion of candidates) {
      const reason = PromotionSelector.ineligibility(promotion, context, quantity);
      if (reason) {
        decisions.push(skip(promotion, reason));
      } else {
        eligible.push(promotion);
      }
    }

    const combined = stack(
      eligible.filter((p) => !p.isExclusive),
      unitPrice,
    );
    const combinedDiscount = Money.round(unitPrice - (combined.at(-1)?.after ?? unitPrice));
    const exclusive = eligible
      .filter((p) => p.isExclusive)
      .map((promotion) => ({ promotion, discount: promotion.discountOn(unitPrice) }))
      .sort((a, b) => b.discount - a.discount || a.promotion.id - b.promotion.id);
    const best = exclusive[0];

    if (best && best.discount > combinedDiscount) {
      decisions.push(
        RuleDecision.use(
          "Promotion",
          best.promotion.id,
          best.promotion.code,
          Money.round(unitPrice - best.discount),
          `${terms(best.promotion, context)}. Exclusive, so it applies on its own: ${Money.format(best.discount)} off ${Money.format(unitPrice)}.`,
        ),
      );
      for (const step of combined) {
        decisions.push(
          skip(
            step.promotion,
            `Exclusive promotion ${best.promotion.code} takes ${Money.format(best.discount)} off each unit, more than the ${Money.format(combinedDiscount)} the combinable promotions give together, and cannot be combined with them.`,
          ),
        );
      }
      for (const other of exclusive.slice(1)) {
        decisions.push(skip(other.promotion, losingExclusive(best.promotion, best.discount, other.discount)));
      }
      return Money.round(unitPrice - best.discount);
    }

    for (const step of combined) {
      decisions.push(
        step.discount === 0
          ? skip(step.promotion, `The unit price is already ${Money.format(step.before)}, so there is nothing left to take off.`)
          : RuleDecision.use(
              "Promotion",
              step.promotion.id,
              step.promotion.code,
              step.after,
              `${terms(step.promotion, context)}. Combinable with other promotions: ${Money.format(step.discount)} off ${Money.format(step.before)}.`,
            ),
      );
    }
    for (const other of exclusive) {
      decisions.push(
        skip(
          other.promotion,
          `Exclusive promotion ${other.promotion.code} would take ${Money.format(other.discount)} off each unit; the combinable promotions take ${Money.format(combinedDiscount)} together, at least as much, so they are used instead.`,
        ),
      );
    }
    return Money.round(unitPrice - combinedDiscount);
  },

  /** Why a targeted promotion does not apply to the line, or null when it does. */
  ineligibility(promotion: Promotion, context: PricingContext, quantity: number): string | null {
    if (promotion.status === "Draft") {
      return `Promotion ${promotion.code} is a draft and has not been published.`;
    }
    if (promotion.status === "Cancelled") {
      return `Promotion ${promotion.code} was cancelled.`;
    }
    if (!promotion.appliesOn(context.date)) {
      return `Promotion ${promotion.code} runs from ${promotion.startsOn} to ${promotion.endsOn}, not on ${context.date}.`;
    }
    if (!promotion.isFor(context.customer?.customerGroupId ?? null)) {
      return `Promotion ${promotion.code} is only for customer group ${PricingContext.groupCode(context, promotion.customerGroupId ?? 0)}.`;
    }
    if (quantity < promotion.minQuantity) {
      return `Promotion ${promotion.code} needs at least ${promotion.minQuantity} units on the line; this line has ${quantity}.`;
    }
    return null;
  },
};

function stack(combinable: readonly Promotion[], unitPrice: number): StackStep[] {
  const ordered = [...combinable].sort(
    (a, b) => (a.discountType === "Percentage" ? 0 : 1) - (b.discountType === "Percentage" ? 0 : 1) || b.value - a.value || a.id - b.id,
  );
  const steps: StackStep[] = [];
  let price = unitPrice;
  for (const promotion of ordered) {
    const discount = promotion.discountOn(price);
    const after = Money.round(price - discount);
    steps.push({ promotion, before: price, discount, after });
    price = after;
  }
  return steps;
}

function losingExclusive(best: Promotion, bestDiscount: number, discount: number): string {
  return bestDiscount > discount
    ? `Only one exclusive promotion applies; ${best.code} takes ${Money.format(bestDiscount)} off each unit against ${Money.format(discount)} for this one.`
    : `Only one exclusive promotion applies; ${best.code} takes as much off and was set up first.`;
}

function terms(promotion: Promotion, context: PricingContext): string {
  const target =
    promotion.target === "AllProducts"
      ? "all products"
      : promotion.target === "Category"
        ? `category ${PricingContext.categoryCode(context, promotion.categoryId ?? 0)}`
        : "selected products";
  const group = promotion.customerGroupId === null ? "" : `, customer group ${PricingContext.groupCode(context, promotion.customerGroupId)} only`;
  const minimum = promotion.minQuantity > 1 ? `, from ${promotion.minQuantity} units` : "";
  return `Promotion ${promotion.code}: ${promotion.describe()}, ${target}${group}${minimum}, ${promotion.startsOn} to ${promotion.endsOn}`;
}

function skip(promotion: Promotion, reason: string): RuleDecision {
  return RuleDecision.skip("Promotion", promotion.id, promotion.code, reason);
}
