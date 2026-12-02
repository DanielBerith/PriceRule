import { z } from "zod";
import { dateOf, daysBetween, isDateOnly, type DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import { PromotionScheduler } from "../../domain/promotions/promotion-scheduler.js";
import {
  DiscountTypes,
  Promotion,
  PromotionStatuses,
  PromotionTargets,
  type PromotionStatus,
  type PromotionTerms,
} from "../../domain/promotions/promotion.js";
import { NotFoundError } from "../../domain/common/errors.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import {
  boolean,
  code,
  date,
  idList,
  integer,
  number,
  numberProblem,
  object,
  oneOf,
  optionalId,
  optionalText,
  pagingShape,
  parse,
  query,
  text,
  type CrossCheck,
} from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

const termsShape = {
  name: text(Promotion.NameMaxLength),
  discountType: oneOf(DiscountTypes),
  value: number(),
  startsOn: date(),
  endsOn: date(),
  target: oneOf(PromotionTargets),
  isExclusive: boolean()
    .nullish()
    .transform((v) => v ?? false),
  categoryId: optionalId(),
  productIds: idList(Promotion.MaxProducts)
    .nullish()
    .transform((v) => v ?? []),
  customerGroupId: optionalId(),
  minQuantity: integer(1, Promotion.MaxMinQuantity)
    .nullish()
    .transform((v) => v ?? 1),
};
export const createPromotionRequest = object({ code: code(Promotion.CodeMaxLength), ...termsShape });
export const updatePromotionRequest = object(termsShape);
export const cancelPromotionRequest = object({ reason: optionalText(Promotion.ReasonMaxLength) });
export const promotionQuery = z.object({
  search: query.text(),
  status: query.oneOf(PromotionStatuses),
  discountType: query.oneOf(DiscountTypes),
  target: query.oneOf(PromotionTargets),
  isExclusive: query.boolean(),
  customerGroupId: query.id(),
  categoryId: query.id(),
  runsOn: query.date(),
  ...pagingShape,
});

/** The checks that depend on more than one field: the value for its discount type, the date span and the target. */
export const termsCheck: CrossCheck = (raw, add) => {
  const { discountType, value, startsOn, endsOn, target, categoryId, productIds } = raw;
  if (typeof value === "number") {
    const problem =
      discountType === "Percentage"
        ? numberProblem(value, { min: 0, max: Promotion.MaxPercentage, decimals: 2 })
        : numberProblem(value, { min: 0, max: Money.MaxPrice, decimals: Money.Decimals });
    if (problem) {
      add("value", problem);
    }
  }
  if (typeof startsOn === "string" && typeof endsOn === "string" && isDateOnly(startsOn) && isDateOnly(endsOn)) {
    if (endsOn < startsOn) {
      add("endsOn", "Must be on or after startsOn.");
    } else if (daysBetween(startsOn, endsOn) + 1 > Promotion.MaxSpanDays) {
      add("endsOn", `A promotion can run for at most ${Promotion.MaxSpanDays} days.`);
    }
  }
  const hasCategory = categoryId !== undefined && categoryId !== null;
  const hasProducts = Array.isArray(productIds) && productIds.length > 0;
  if (target === "AllProducts") {
    if (hasCategory) add("categoryId", "Must be empty when the target is AllProducts.");
    if (hasProducts) add("productIds", "Must be empty when the target is AllProducts.");
  } else if (target === "Category") {
    if (!hasCategory) add("categoryId", "Required when the target is Category.");
    if (hasProducts) add("productIds", "Must be empty when the target is Category.");
  } else if (target === "Products") {
    if (!hasProducts) add("productIds", "Required when the target is Products.");
    if (hasCategory) add("categoryId", "Must be empty when the target is Products.");
  }
};

export interface PromotionDto extends PromotionTerms {
  id: number;
  code: string;
  description: string;
  productIds: number[];
  status: PromotionStatus;
  allowedTransitions: PromotionStatus[];
  appliesToday: boolean;
  activatedBy: string | null;
  activatedAt: Date | null;
  startedAt: Date | null;
  endedAt: Date | null;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
  createdAt: Date;
}

export interface ScheduleRunDto {
  date: DateOnly;
  started: string[];
  ended: string[];
}

export class PromotionService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<PromotionDto> {
    const filter = parse(promotionQuery, input);
    return this.#uow.read((tx) => {
      const today = dateOf(tx.now);
      return mapPage(tx.promotions.list(filter), (p) => toPromotionDto(p, today));
    });
  }

  get(id: number): PromotionDto {
    return this.#uow.read((tx) => toPromotionDto(found(tx.promotions.get(id), Entities.promotion, id), dateOf(tx.now)));
  }

  create(actor: string, input: unknown): Promise<PromotionDto> {
    const { code: promotionCode, ...terms } = parse(createPromotionRequest, input, termsCheck);
    return this.#uow.write(actor, (tx) => {
      ensureReferences(tx, terms);
      const promotion = Promotion.create(promotionCode, terms, tx.now);
      if (tx.promotions.codeTaken(promotion.code)) {
        throw new ConflictError(`Promotion code ${promotion.code} is already in use.`);
      }
      tx.promotions.add(promotion);
      tx.save();
      return toPromotionDto(promotion, dateOf(tx.now));
    });
  }

  update(actor: string, id: number, input: unknown): Promise<PromotionDto> {
    const terms = parse(updatePromotionRequest, input, termsCheck);
    return this.#change(actor, id, (tx, promotion) => {
      ensureReferences(tx, terms);
      promotion.update(terms);
    });
  }

  /** Publishes a draft: it starts running now if its first day has come, otherwise on that day. */
  activate(actor: string, id: number): Promise<PromotionDto> {
    return this.#change(actor, id, (tx, promotion) => promotion.activate(dateOf(tx.now), tx.actor, tx.now));
  }

  cancel(actor: string, id: number, input: unknown): Promise<PromotionDto> {
    const request = parse(cancelPromotionRequest, input);
    return this.#change(actor, id, (tx, promotion) => promotion.cancel(tx.actor, request.reason, tx.now));
  }

  /** Starts the scheduled promotions whose first day has come and ends the running ones whose last day has passed. A second run the same day finds nothing to do. */
  runSchedule(actor: string): Promise<ScheduleRunDto> {
    return this.#uow.write(actor, (tx) => {
      const today = dateOf(tx.now);
      const changes = PromotionScheduler.run(tx.promotions.due(today), today, tx.now);
      return { date: today, started: changes.started.map((p) => p.code), ended: changes.ended.map((p) => p.code) };
    });
  }

  #change(actor: string, id: number, change: (tx: Transaction<Repositories>, promotion: Promotion) => void): Promise<PromotionDto> {
    return this.#uow.write(actor, (tx) => {
      const promotion = found(tx.promotions.get(id), Entities.promotion, id);
      change(tx, promotion);
      return toPromotionDto(promotion, dateOf(tx.now));
    });
  }
}

function ensureReferences(tx: Transaction<Repositories>, terms: PromotionTerms): void {
  if (terms.categoryId !== null) {
    found(tx.categories.get(terms.categoryId), Entities.category, terms.categoryId);
  }
  if (terms.customerGroupId !== null) {
    found(tx.customerGroups.get(terms.customerGroupId), Entities.customerGroup, terms.customerGroupId);
  }
  const products = tx.products.byIds(terms.productIds);
  const missing = terms.productIds.find((id) => !products.has(id));
  if (missing !== undefined) {
    throw new NotFoundError(Entities.product, missing);
  }
}

export function toPromotionDto(promotion: Promotion, today: DateOnly): PromotionDto {
  const s = promotion.state;
  return {
    id: promotion.id,
    code: promotion.code,
    name: s.name,
    discountType: s.discountType,
    value: s.value,
    description: promotion.describe(),
    startsOn: s.startsOn,
    endsOn: s.endsOn,
    isExclusive: s.isExclusive,
    target: s.target,
    categoryId: s.categoryId,
    productIds: [...s.productIds],
    customerGroupId: s.customerGroupId,
    minQuantity: s.minQuantity,
    status: s.status,
    allowedTransitions: promotion.allowedTransitions,
    appliesToday: promotion.appliesOn(today),
    activatedBy: s.activatedBy,
    activatedAt: s.activatedAt,
    startedAt: s.startedAt,
    endedAt: s.endedAt,
    cancelledBy: s.cancelledBy,
    cancelledAt: s.cancelledAt,
    cancellationReason: s.cancellationReason,
    createdAt: promotion.createdAt,
  };
}
