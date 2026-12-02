import { z } from "zod";
import { Product } from "../../domain/catalogue/product.js";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import type { PricingContext } from "../../domain/pricing/pricing-context.js";
import { QuoteCalculator, type BasketLine, type PricedLine } from "../../domain/pricing/quote-calculator.js";
import type { PricingRule, RuleDecision } from "../../domain/pricing/rule-decision.js";
import { RequestValidationError, type FieldErrors } from "../common/errors.js";
import type { Transaction } from "../common/ports.js";
import { integer, list, object, optionalDate, optionalId, optionalText, parse, query } from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const quoteRequest = object({
  customerId: optionalId(),
  date: optionalDate(),
  lines: list(object({ productId: optionalId(), sku: optionalText(Product.SkuMaxLength), quantity: integer(1, QuoteCalculator.MaxQuantity) }), {
    min: 1,
    max: QuoteCalculator.MaxLines,
    minMessage: "Required.",
  }),
});
export const productPriceQuery = z.object({ customerId: query.id(), quantity: query.integer(1, QuoteCalculator.MaxQuantity), date: query.date() });

export interface QuoteLineDto {
  lineNumber: number;
  productId: number;
  sku: string;
  productName: string;
  quantity: number;
  basePrice: number;
  priceSource: PricingRule;
  listUnitPrice: number;
  unitPrice: number;
  netUnitPrice: number;
  grossAmount: number;
  discountAmount: number;
  netAmount: number;
  summary: string;
  rules: RuleDecision[];
}

export interface QuoteDto {
  date: DateOnly;
  customerId: number | null;
  customerNumber: string | null;
  customerGroupId: number | null;
  customerGroupCode: string | null;
  lineCount: number;
  quantity: number;
  grossTotal: number;
  discountTotal: number;
  netTotal: number;
  rulesApplied: string[];
  lines: QuoteLineDto[];
}

/**
 * Prices baskets. A quote is a calculation only: it changes nothing, so it is not audited and can be asked for any
 * date to see the prices that applied or will apply then.
 */
export class QuoteService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  quote(input: unknown): QuoteDto {
    const request = parse(quoteRequest, input, (raw, add) => {
      if (!Array.isArray(raw.lines)) {
        return;
      }
      raw.lines.forEach((line: unknown, i) => {
        if (typeof line === "object" && line !== null) {
          const { productId, sku } = line as Record<string, unknown>;
          const hasId = productId !== undefined && productId !== null;
          const hasSku = typeof sku === "string" && sku.trim() !== "";
          if (hasId === hasSku) {
            add(`lines[${i}]`, "Give either productId or sku.");
          }
        }
      });
    });
    return this.#uow.read((tx) => {
      const lines = resolveLines(tx, request.lines);
      const context = pricingContext(
        tx,
        request.customerId,
        request.date ?? dateOf(tx.now),
        lines.map((l) => l.product.id),
      );
      const basket = QuoteCalculator.quote(context, lines);
      return {
        date: basket.date,
        customerId: context.customer?.id ?? null,
        customerNumber: context.customer?.number ?? null,
        customerGroupId: context.group?.id ?? null,
        customerGroupCode: context.group?.code ?? null,
        lineCount: basket.lines.length,
        quantity: basket.quantity,
        grossTotal: basket.grossTotal,
        discountTotal: basket.discountTotal,
        netTotal: basket.netTotal,
        rulesApplied: [...new Set(basket.lines.flatMap((l) => l.rules.filter((r) => r.applied).map((r) => r.reference)))],
        lines: basket.lines.map(toLineDto),
      };
    });
  }

  priceProduct(productId: number, input: unknown): QuoteLineDto {
    const request = parse(productPriceQuery, input);
    return this.#uow.read((tx) => {
      const product = found(tx.products.get(productId), Entities.product, productId);
      const context = pricingContext(tx, request.customerId ?? null, request.date ?? dateOf(tx.now), [productId]);
      context.customer?.ensureActive();
      return toLineDto(QuoteCalculator.priceLine(context, { product, quantity: request.quantity ?? 1 }, 1));
    });
  }
}

function resolveLines(tx: Transaction<Repositories>, lines: readonly { productId: number | null; sku: string | null; quantity: number }[]): BasketLine[] {
  const byId = tx.products.byIds([...new Set(lines.flatMap((l) => (l.productId === null ? [] : [l.productId])))]);
  const bySku = tx.products.bySkus([...new Set(lines.flatMap((l) => (l.sku === null ? [] : [l.sku.toUpperCase()])))]);
  const errors: FieldErrors = {};
  const resolved: BasketLine[] = [];
  lines.forEach((line, i) => {
    const product = line.productId !== null ? byId.get(line.productId) : bySku.get(line.sku?.toUpperCase() ?? "");
    if (product) {
      resolved.push({ product, quantity: line.quantity });
    } else if (line.productId !== null) {
      errors[`lines[${i}].productId`] = [`There is no product ${line.productId}.`];
    } else {
      errors[`lines[${i}].sku`] = [`There is no product with SKU ${line.sku}.`];
    }
  });
  if (Object.keys(errors).length > 0) {
    throw new RequestValidationError(errors);
  }
  return resolved;
}

function pricingContext(tx: Transaction<Repositories>, customerId: number | null, date: DateOnly, productIds: readonly number[]): PricingContext {
  const customer = customerId === null ? null : found(tx.customers.get(customerId), Entities.customer, customerId);
  const groupId = customer?.customerGroupId ?? null;
  const promotions = tx.promotions.appliesOn(date);
  return {
    date,
    customer,
    group: groupId === null ? null : (tx.customerGroups.get(groupId) ?? null),
    customerPrices: customer ? tx.customerPrices.validOn(customer.id, productIds, date) : [],
    groupList: groupId === null ? null : (tx.priceLists.inForce(date, groupId) ?? null),
    generalList: tx.priceLists.inForce(date, null) ?? null,
    promotions,
    groupCodes: tx.customerGroups.codes([...new Set(promotions.flatMap((p) => (p.customerGroupId === null ? [] : [p.customerGroupId])))]),
    categoryCodes: tx.categories.codes([...new Set(promotions.flatMap((p) => (p.categoryId === null ? [] : [p.categoryId])))]),
  };
}

function toLineDto(line: PricedLine): QuoteLineDto {
  return {
    lineNumber: line.lineNumber,
    productId: line.product.id,
    sku: line.product.sku,
    productName: line.product.name,
    quantity: line.quantity,
    basePrice: line.product.basePrice,
    priceSource: line.priceSource,
    listUnitPrice: line.listUnitPrice,
    unitPrice: line.unitPrice,
    netUnitPrice: line.netUnitPrice,
    grossAmount: line.grossAmount,
    discountAmount: line.discountAmount,
    netAmount: line.netAmount,
    summary: line.summary,
    rules: line.rules,
  };
}
