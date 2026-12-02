import { ActorMaxLength } from "../auditing/audit-entry.js";
import { daysBetween, type DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { hasAtMostDecimals } from "../common/numbers.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { PromotionEnded, PromotionStarted } from "./promotion-events.js";

export const PromotionStatuses = ["Draft", "Scheduled", "Running", "Ended", "Cancelled"] as const;
export type PromotionStatus = (typeof PromotionStatuses)[number];
export const DiscountTypes = ["Percentage", "FixedAmount"] as const;
export type DiscountType = (typeof DiscountTypes)[number];
export const PromotionTargets = ["AllProducts", "Category", "Products"] as const;
export type PromotionTarget = (typeof PromotionTargets)[number];

/** What a promotion gives, when, and to which products and customers. */
export interface PromotionTerms {
  name: string;
  discountType: DiscountType;
  value: number;
  startsOn: DateOnly;
  endsOn: DateOnly;
  isExclusive: boolean;
  target: PromotionTarget;
  categoryId: number | null;
  productIds: readonly number[];
  customerGroupId: number | null;
  /** The fewest units an order line needs for the promotion to apply. */
  minQuantity: number;
}

export interface PromotionState extends PromotionTerms {
  id: number;
  version: number;
  code: string;
  status: PromotionStatus;
  createdAt: Date;
  activatedBy: string | null;
  activatedAt: Date | null;
  startedAt: Date | null;
  endedAt: Date | null;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
}

/**
 * A discount for a date range on all products, a category or chosen products, optionally for one customer group
 * and from a minimum quantity per line. Combinable promotions stack; an exclusive one only ever applies on its own.
 */
export class Promotion extends AggregateRoot {
  static readonly CodeMaxLength = 30;
  static readonly NameMaxLength = 150;
  static readonly ReasonMaxLength = 500;
  static readonly MaxSpanDays = 366;
  static readonly MaxProducts = 100;
  static readonly MaxMinQuantity = 10_000;
  static readonly MaxPercentage = 100;
  static readonly Transitions = new StatusTransitions<PromotionStatus>("Promotion", PromotionStatuses)
    .allow("Draft", "Scheduled", "Running", "Cancelled")
    .allow("Scheduled", "Running", "Cancelled")
    .allow("Running", "Ended", "Cancelled");

  readonly code: string;
  readonly createdAt: Date;
  #state: PromotionState;

  private constructor(state: PromotionState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#state = { ...state, productIds: [...state.productIds] };
  }

  static create(code: string, terms: PromotionTerms, now: Date): Promotion {
    return new Promotion({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", Promotion.CodeMaxLength),
      ...checked(terms),
      status: "Draft",
      createdAt: now,
      activatedBy: null,
      activatedAt: null,
      startedAt: null,
      endedAt: null,
      cancelledBy: null,
      cancelledAt: null,
      cancellationReason: null,
    });
  }

  static restore(state: PromotionState): Promotion {
    return new Promotion(state);
  }

  get state(): Readonly<PromotionState> {
    return this.#state;
  }

  get terms(): PromotionTerms {
    const { name, discountType, value, startsOn, endsOn, isExclusive, target, categoryId, productIds, customerGroupId, minQuantity } = this.#state;
    return { name, discountType, value, startsOn, endsOn, isExclusive, target, categoryId, productIds, customerGroupId, minQuantity };
  }

  get status(): PromotionStatus {
    return this.#state.status;
  }

  get discountType(): DiscountType {
    return this.#state.discountType;
  }

  get value(): number {
    return this.#state.value;
  }

  get startsOn(): DateOnly {
    return this.#state.startsOn;
  }

  get endsOn(): DateOnly {
    return this.#state.endsOn;
  }

  get isExclusive(): boolean {
    return this.#state.isExclusive;
  }

  get target(): PromotionTarget {
    return this.#state.target;
  }

  get categoryId(): number | null {
    return this.#state.categoryId;
  }

  get customerGroupId(): number | null {
    return this.#state.customerGroupId;
  }

  get minQuantity(): number {
    return this.#state.minQuantity;
  }

  get allowedTransitions(): PromotionStatus[] {
    return Promotion.Transitions.allowedFrom(this.status);
  }

  update(terms: PromotionTerms): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError("promotion_not_draft", `Promotion ${this.code} is ${this.status}; only a draft can be changed.`);
    }
    this.#state = { ...this.#state, ...checked(terms) };
  }

  activate(today: DateOnly, activatedBy: string, now: Date): void {
    const next: PromotionStatus = this.startsOn <= today ? "Running" : "Scheduled";
    Promotion.Transitions.ensureCanTransition(this.status, next);
    if (this.endsOn < today) {
      throw new BusinessRuleError("promotion_expired", `Promotion ${this.code} ended on ${this.endsOn} and cannot be activated.`);
    }
    this.#state.activatedBy = Guard.text(activatedBy, "Activated by", ActorMaxLength);
    this.#state.activatedAt = now;
    if (next === "Running") {
      this.#startRunning(now);
    } else {
      this.#state.status = "Scheduled";
    }
  }

  start(today: DateOnly, now: Date): void {
    Promotion.Transitions.ensureCanTransition(this.status, "Running");
    if (this.startsOn > today) {
      throw new BusinessRuleError("promotion_not_due", `Promotion ${this.code} starts on ${this.startsOn}.`);
    }
    this.#startRunning(now);
  }

  end(today: DateOnly, now: Date): void {
    Promotion.Transitions.ensureCanTransition(this.status, "Ended");
    if (this.endsOn >= today) {
      throw new BusinessRuleError("promotion_still_running", `Promotion ${this.code} runs until ${this.endsOn}.`);
    }
    this.#state.status = "Ended";
    this.#state.endedAt = now;
    this.raise((): PromotionEnded => ({ type: "PromotionEnded", occurredAt: now, promotionId: this.id, code: this.code, endsOn: this.endsOn, wasCancelled: false }));
  }

  cancel(cancelledBy: string, reason: string | null, now: Date): void {
    Promotion.Transitions.ensureCanTransition(this.status, "Cancelled");
    const wasRunning = this.status === "Running";
    this.#state.status = "Cancelled";
    this.#state.cancelledBy = Guard.text(cancelledBy, "Cancelled by", ActorMaxLength);
    this.#state.cancelledAt = now;
    this.#state.cancellationReason = Guard.optionalText(reason, "Reason", Promotion.ReasonMaxLength);
    if (wasRunning) {
      this.#state.endedAt = now;
      this.raise((): PromotionEnded => ({ type: "PromotionEnded", occurredAt: now, promotionId: this.id, code: this.code, endsOn: this.endsOn, wasCancelled: true }));
    }
  }

  /** Published, not cancelled, and the date within its range. The status catches up with the dates later, so the dates decide. */
  appliesOn(date: DateOnly): boolean {
    return (this.status === "Scheduled" || this.status === "Running" || this.status === "Ended") && this.startsOn <= date && date <= this.endsOn;
  }

  targets(productId: number, categoryId: number): boolean {
    switch (this.target) {
      case "AllProducts":
        return true;
      case "Category":
        return this.categoryId === categoryId;
      default:
        return this.#state.productIds.includes(productId);
    }
  }

  isFor(customerGroupId: number | null): boolean {
    return this.customerGroupId === null || this.customerGroupId === customerGroupId;
  }

  /** The discount on one unit, never more than the price itself. */
  discountOn(unitPrice: number): number {
    const discount = this.discountType === "Percentage" ? Money.round((unitPrice * this.value) / 100) : this.value;
    return Math.min(discount, unitPrice);
  }

  describe(): string {
    return this.discountType === "Percentage" ? `${this.value}% off` : `${Money.format(this.value)} off each unit`;
  }

  #startRunning(now: Date): void {
    this.#state.status = "Running";
    this.#state.startedAt = now;
    this.raise((): PromotionStarted => ({ type: "PromotionStarted", occurredAt: now, promotionId: this.id, code: this.code, startsOn: this.startsOn, endsOn: this.endsOn }));
  }
}

function checked(terms: PromotionTerms): PromotionTerms {
  if (!DiscountTypes.includes(terms.discountType) || !PromotionTargets.includes(terms.target)) {
    throw new BusinessRuleError("invalid_promotion", "The discount type or target is not valid.");
  }
  const value = terms.discountType === "Percentage" ? percentage(terms.value) : Money.price(terms.value, "The discount");
  if (terms.endsOn < terms.startsOn) {
    throw new BusinessRuleError("invalid_validity", "The end date cannot be before the start date.");
  }
  if (daysBetween(terms.startsOn, terms.endsOn) + 1 > Promotion.MaxSpanDays) {
    throw new BusinessRuleError("promotion_too_long", `A promotion can run for at most ${Promotion.MaxSpanDays} days.`);
  }
  const products = [...terms.productIds];
  const hasCategory = terms.categoryId !== null;
  if (terms.target === "AllProducts" && (hasCategory || products.length > 0)) {
    throw new BusinessRuleError("invalid_target", "A promotion on all products cannot name a category or products.");
  }
  if (terms.target === "Category" && (!hasCategory || products.length > 0)) {
    throw new BusinessRuleError("invalid_target", "A promotion on a category names the category and no products.");
  }
  if (terms.target === "Products" && (products.length === 0 || products.length > Promotion.MaxProducts || hasCategory)) {
    throw new BusinessRuleError("invalid_target", `A promotion on products names between 1 and ${Promotion.MaxProducts} products and no category.`);
  }
  if (new Set(products).size !== products.length) {
    throw new BusinessRuleError("invalid_target", "A product can only be named once.");
  }
  return {
    name: Guard.text(terms.name, "Name", Promotion.NameMaxLength),
    discountType: terms.discountType,
    value,
    startsOn: terms.startsOn,
    endsOn: terms.endsOn,
    isExclusive: terms.isExclusive,
    target: terms.target,
    categoryId: terms.categoryId,
    productIds: products.sort((a, b) => a - b),
    customerGroupId: terms.customerGroupId,
    minQuantity: Guard.range(terms.minQuantity, "The minimum quantity", 1, Promotion.MaxMinQuantity),
  };
}

function percentage(value: number): number {
  if (!Number.isFinite(value) || value <= 0 || value > Promotion.MaxPercentage || !hasAtMostDecimals(value, 2)) {
    throw new BusinessRuleError("invalid_percentage", `A percentage must be more than 0 and at most ${Promotion.MaxPercentage}, with at most 2 decimals.`);
  }
  return value;
}
