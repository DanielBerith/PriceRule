import type { Product } from "../catalogue/product.js";
import type { DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { sum } from "../common/numbers.js";
import { ListPriceResolver, type ListPrice } from "./list-price-resolver.js";
import type { PricingContext } from "./pricing-context.js";
import { PromotionSelector } from "./promotion-selector.js";
import { RuleDecision, type PricingRule } from "./rule-decision.js";

export interface BasketLine {
  product: Product;
  quantity: number;
}

/** listUnitPrice is the starting price, unitPrice the price after any volume break, netUnitPrice the price after promotions. */
export interface PricedLine {
  lineNumber: number;
  product: Product;
  quantity: number;
  priceSource: PricingRule;
  listUnitPrice: number;
  unitPrice: number;
  netUnitPrice: number;
  grossAmount: number;
  discountAmount: number;
  netAmount: number;
  rules: RuleDecision[];
  /** The applied rules in order with the unit price each left, such as "GEN-2026 12.00, then SPRING10 10.80". */
  summary: string;
}

export interface PricedBasket {
  date: DateOnly;
  lines: PricedLine[];
  quantity: number;
  grossTotal: number;
  discountTotal: number;
  netTotal: number;
}

/** Prices each line by precedence, then the volume break of that price list, then promotions. */
export const QuoteCalculator = {
  MaxLines: 100,
  MaxQuantity: 100_000,

  quote(context: PricingContext, lines: readonly BasketLine[]): PricedBasket {
    if (lines.length === 0 || lines.length > QuoteCalculator.MaxLines) {
      throw new BusinessRuleError("invalid_basket", `A basket has between 1 and ${QuoteCalculator.MaxLines} lines.`);
    }
    const seen = new Set<number>();
    for (const line of lines) {
      if (seen.has(line.product.id)) {
        throw new BusinessRuleError("duplicate_product", `Product ${line.product.sku} is on more than one line; put the whole quantity on one line.`);
      }
      seen.add(line.product.id);
    }
    context.customer?.ensureActive();
    const priced = lines.map((line, index) => QuoteCalculator.priceLine(context, line, index + 1));
    return {
      date: context.date,
      lines: priced,
      quantity: priced.reduce((total, line) => total + line.quantity, 0),
      grossTotal: sum(priced.map((l) => l.grossAmount)),
      discountTotal: sum(priced.map((l) => l.discountAmount)),
      netTotal: sum(priced.map((l) => l.netAmount)),
    };
  },

  priceLine(context: PricingContext, line: BasketLine, lineNumber: number): PricedLine {
    const { product, quantity } = line;
    product.ensureActive();
    Guard.range(quantity, "The quantity", 1, QuoteCalculator.MaxQuantity);
    const rules: RuleDecision[] = [];
    const listPrice = ListPriceResolver.resolve(context, product, rules);
    const unitPrice = applyVolumeBreak(listPrice, quantity, rules);
    const netUnitPrice = PromotionSelector.apply(context, product, quantity, listPrice, unitPrice, rules);
    const grossAmount = Money.round(listPrice.unitPrice * quantity);
    const netAmount = Money.round(netUnitPrice * quantity);
    return {
      lineNumber,
      product,
      quantity,
      priceSource: listPrice.source,
      listUnitPrice: listPrice.unitPrice,
      unitPrice,
      netUnitPrice,
      grossAmount,
      discountAmount: Money.round(grossAmount - netAmount),
      netAmount,
      rules,
      summary: rules
        .filter((r) => r.applied)
        .map((r) => `${r.reference} ${Money.format(r.unitPrice ?? 0)}`)
        .join(", then "),
    };
  },
};

function applyVolumeBreak(listPrice: ListPrice, quantity: number, rules: RuleDecision[]): number {
  const { list, entry } = listPrice;
  if (!list || !entry || entry.breaks.length === 0) {
    return listPrice.unitPrice;
  }
  const { unitPrice, applied } = entry.priceFor(quantity);
  if (applied) {
    rules.push(
      RuleDecision.use(
        "VolumeBreak",
        list.id,
        `${list.code} from ${applied.minQuantity}`,
        unitPrice,
        `From ${applied.minQuantity} units price list ${list.code} has ${Money.format(applied.unitPrice)} instead of ${Money.format(entry.unitPrice)}; the line has ${quantity}.`,
      ),
    );
  }
  const next = entry.breaks.find((b) => b.minQuantity > quantity);
  if (next) {
    rules.push(
      RuleDecision.skip(
        "VolumeBreak",
        list.id,
        `${list.code} from ${next.minQuantity}`,
        `From ${next.minQuantity} units the price would be ${Money.format(next.unitPrice)}; the line has ${quantity}.`,
      ),
    );
  }
  return unitPrice;
}
