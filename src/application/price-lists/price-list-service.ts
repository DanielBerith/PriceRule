import { z } from "zod";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ValidityPeriod } from "../../domain/common/validity-period.js";
import { PriceList, PriceListStatuses, type PriceListStatus } from "../../domain/price-lists/price-list.js";
import { VolumeBreaks, type VolumeBreak } from "../../domain/price-lists/volume-breaks.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { price } from "../common/prices.js";
import { code, date, integer, list, object, optionalDate, optionalId, pagingShape, parse, query, text } from "../common/validation.js";
import { periodCheck } from "../customers/customer-price-service.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

const periodShape = { validFrom: date(), validTo: optionalDate() };
export const createPriceListRequest = object({
  code: code(PriceList.CodeMaxLength),
  name: text(PriceList.NameMaxLength),
  customerGroupId: optionalId(),
  ...periodShape,
});
export const updatePriceListRequest = object({ name: text(PriceList.NameMaxLength), customerGroupId: optionalId(), ...periodShape });
export const setEntryRequest = object({
  unitPrice: price(),
  breaks: list(object({ minQuantity: integer(2, VolumeBreaks.MaxQuantity), unitPrice: price() }), { max: VolumeBreaks.MaxBreaks })
    .nullish()
    .transform((breaks) => breaks ?? []),
});
export const endPriceListRequest = object({ validTo: date() });
export const copyPriceListRequest = object({ code: code(PriceList.CodeMaxLength), name: text(PriceList.NameMaxLength), ...periodShape });
export const priceListQuery = z.object({
  search: query.text(),
  customerGroupId: query.id(),
  isGeneral: query.boolean(),
  status: query.oneOf(PriceListStatuses),
  inForceOn: query.date(),
  productId: query.id(),
  ...pagingShape,
});

export interface PriceListEntryDto {
  productId: number;
  sku: string;
  productName: string;
  unitPrice: number;
  basePrice: number;
  breaks: VolumeBreak[];
}

export interface PriceListSummaryDto {
  id: number;
  code: string;
  name: string;
  customerGroupId: number | null;
  customerGroupCode: string | null;
  isGeneral: boolean;
  validFrom: DateOnly;
  validTo: DateOnly | null;
  status: PriceListStatus;
  isInForceToday: boolean;
  entryCount: number;
  createdAt: Date;
}

export interface PriceListDto extends Omit<PriceListSummaryDto, "entryCount"> {
  allowedTransitions: PriceListStatus[];
  activatedBy: string | null;
  activatedAt: Date | null;
  archivedAt: Date | null;
  entries: PriceListEntryDto[];
}

/** Draft lists are edited freely; activating one checks it against the active lists for the same customers. */
export class PriceListService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<PriceListSummaryDto> {
    const filter = parse(priceListQuery, input, (raw, add) => {
      if (String(raw.isGeneral).toLowerCase() === "true" && raw.customerGroupId !== undefined && raw.customerGroupId !== "") {
        add("isGeneral", "Cannot be true together with customerGroupId.");
      }
    });
    return this.#uow.read((tx) => {
      const page = tx.priceLists.list(filter);
      const codes = groupCodes(tx, page.items);
      const today = dateOf(tx.now);
      return { ...page, items: page.items.map((l) => ({ ...summary(l, codes, today), entryCount: l.entries.length })) };
    });
  }

  get(id: number): PriceListDto {
    return this.#uow.read((tx) => dto(tx, found(tx.priceLists.get(id), Entities.priceList, id)));
  }

  create(actor: string, input: unknown): Promise<PriceListDto> {
    const request = parse(createPriceListRequest, input, periodCheck);
    return this.#uow.write(actor, (tx) => {
      ensureGroup(tx, request.customerGroupId);
      const priceList = PriceList.create(request.code, request.name, request.customerGroupId, new ValidityPeriod(request.validFrom, request.validTo), tx.now);
      return dto(tx, add(tx, priceList));
    });
  }

  update(actor: string, id: number, input: unknown): Promise<PriceListDto> {
    const request = parse(updatePriceListRequest, input, periodCheck);
    return this.#change(actor, id, (tx, priceList) => {
      ensureGroup(tx, request.customerGroupId);
      priceList.update(request.name, request.customerGroupId, new ValidityPeriod(request.validFrom, request.validTo));
    });
  }

  setEntry(actor: string, id: number, productId: number, input: unknown): Promise<PriceListDto> {
    const request = parse(setEntryRequest, input);
    return this.#change(actor, id, (tx, priceList) => {
      found(tx.products.get(productId), Entities.product, productId);
      priceList.setEntry(productId, request.unitPrice, request.breaks);
    });
  }

  removeEntry(actor: string, id: number, productId: number): Promise<PriceListDto> {
    return this.#change(actor, id, (_tx, priceList) => priceList.removeEntry(productId));
  }

  /** Activated by the acting user. The other active lists are read in the same write transaction, so two activations cannot both pass the overlap check. */
  activate(actor: string, id: number): Promise<PriceListDto> {
    return this.#change(actor, id, (tx, priceList) => {
      priceList.activate(tx.priceLists.active(priceList.customerGroupId), dateOf(tx.now), tx.actor, tx.now);
    });
  }

  end(actor: string, id: number, input: unknown): Promise<PriceListDto> {
    const request = parse(endPriceListRequest, input);
    return this.#change(actor, id, (tx, priceList) => priceList.endOn(request.validTo, dateOf(tx.now)));
  }

  archive(actor: string, id: number): Promise<PriceListDto> {
    return this.#change(actor, id, (tx, priceList) => priceList.archive(tx.now));
  }

  /** Starts a new draft with the same customers and prices, for preparing the next price change. */
  copy(actor: string, id: number, input: unknown): Promise<PriceListDto> {
    const request = parse(copyPriceListRequest, input, periodCheck);
    return this.#uow.write(actor, (tx) => {
      const source = found(tx.priceLists.get(id), Entities.priceList, id);
      const copy = source.copyAs(request.code, request.name, new ValidityPeriod(request.validFrom, request.validTo), tx.now);
      return dto(tx, add(tx, copy));
    });
  }

  #change(actor: string, id: number, change: (tx: Transaction<Repositories>, priceList: PriceList) => void): Promise<PriceListDto> {
    return this.#uow.write(actor, (tx) => {
      const priceList = found(tx.priceLists.get(id), Entities.priceList, id);
      change(tx, priceList);
      tx.save();
      return dto(tx, priceList);
    });
  }
}

function add(tx: Transaction<Repositories>, priceList: PriceList): PriceList {
  if (tx.priceLists.codeTaken(priceList.code)) {
    throw new ConflictError(`Price list code ${priceList.code} is already in use.`);
  }
  tx.priceLists.add(priceList);
  tx.save();
  return priceList;
}

function ensureGroup(tx: Transaction<Repositories>, groupId: number | null): void {
  if (groupId !== null) {
    found(tx.customerGroups.get(groupId), Entities.customerGroup, groupId);
  }
}

function groupCodes(tx: Transaction<Repositories>, lists: readonly PriceList[]): Map<number, string> {
  return tx.customerGroups.codes([...new Set(lists.flatMap((l) => (l.customerGroupId === null ? [] : [l.customerGroupId])))]);
}

function summary(priceList: PriceList, codes: ReadonlyMap<number, string>, today: DateOnly): Omit<PriceListSummaryDto, "entryCount"> {
  return {
    id: priceList.id,
    code: priceList.code,
    name: priceList.name,
    customerGroupId: priceList.customerGroupId,
    customerGroupCode: priceList.customerGroupId === null ? null : (codes.get(priceList.customerGroupId) ?? null),
    isGeneral: priceList.isGeneral,
    validFrom: priceList.validFrom,
    validTo: priceList.validTo,
    status: priceList.status,
    isInForceToday: priceList.isInForceOn(today),
    createdAt: priceList.createdAt,
  };
}

function dto(tx: Transaction<Repositories>, priceList: PriceList): PriceListDto {
  const products = tx.products.byIds(priceList.entries.map((e) => e.productId));
  const entries = priceList.entries.map((e) => {
    const product = products.get(e.productId);
    return {
      productId: e.productId,
      sku: product?.sku ?? "",
      productName: product?.name ?? "",
      unitPrice: e.unitPrice,
      basePrice: product?.basePrice ?? 0,
      breaks: e.breaks.map((b) => ({ minQuantity: b.minQuantity, unitPrice: b.unitPrice })),
    };
  });
  return {
    ...summary(priceList, groupCodes(tx, [priceList]), dateOf(tx.now)),
    allowedTransitions: priceList.allowedTransitions,
    activatedBy: priceList.activatedBy,
    activatedAt: priceList.activatedAt,
    archivedAt: priceList.archivedAt,
    entries: entries.sort((a, b) => (a.sku < b.sku ? -1 : a.sku > b.sku ? 1 : 0)),
  };
}
