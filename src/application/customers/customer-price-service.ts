import { z } from "zod";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ValidityPeriod } from "../../domain/common/validity-period.js";
import { CustomerPrice } from "../../domain/customers/customer-price.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { price } from "../common/prices.js";
import { date, id, object, optionalDate, pagingShape, parse, query, type CrossCheck } from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

const termsShape = { unitPrice: price(), validFrom: date(), validTo: optionalDate() };
export const createCustomerPriceRequest = object({ customerId: id(), productId: id(), ...termsShape });
export const updateCustomerPriceRequest = object(termsShape);
export const customerPriceQuery = z.object({ customerId: query.id(), productId: query.id(), validOn: query.date(), ...pagingShape });

export const periodCheck: CrossCheck = (raw, add) => {
  const { validFrom, validTo } = raw;
  if (typeof validFrom === "string" && typeof validTo === "string" && validTo < validFrom) {
    add("validTo", "Must be on or after validFrom.");
  }
};

export interface CustomerPriceDto {
  id: number;
  customerId: number;
  customerNumber: string;
  productId: number;
  sku: string;
  unitPrice: number;
  basePrice: number;
  validFrom: DateOnly;
  validTo: DateOnly | null;
  isValidToday: boolean;
  createdAt: Date;
}

/** Prices agreed with single customers. Two prices for the same customer and product never overlap. */
export class CustomerPriceService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<CustomerPriceDto> {
    const filter = parse(customerPriceQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.customerPrices.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): CustomerPriceDto {
    return this.#uow.read((tx) => dto(tx, found(tx.customerPrices.get(id), Entities.customerPrice, id)));
  }

  create(actor: string, input: unknown): Promise<CustomerPriceDto> {
    const request = parse(createCustomerPriceRequest, input, periodCheck);
    return this.#uow.write(actor, (tx) => {
      found(tx.customers.get(request.customerId), Entities.customer, request.customerId);
      found(tx.products.get(request.productId), Entities.product, request.productId);
      const existing = tx.customerPrices.of(request.customerId, request.productId);
      const customerPrice = CustomerPrice.create(
        request.customerId,
        request.productId,
        request.unitPrice,
        new ValidityPeriod(request.validFrom, request.validTo),
        existing,
        tx.now,
      );
      tx.customerPrices.add(customerPrice);
      tx.save();
      return dto(tx, customerPrice);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<CustomerPriceDto> {
    const request = parse(updateCustomerPriceRequest, input, periodCheck);
    return this.#uow.write(actor, (tx) => {
      const customerPrice = found(tx.customerPrices.get(id), Entities.customerPrice, id);
      const existing = tx.customerPrices.of(customerPrice.customerId, customerPrice.productId);
      customerPrice.change(request.unitPrice, new ValidityPeriod(request.validFrom, request.validTo), existing);
      return dto(tx, customerPrice);
    });
  }

  delete(actor: string, id: number): Promise<void> {
    return this.#uow.write(actor, (tx) => {
      tx.customerPrices.remove(found(tx.customerPrices.get(id), Entities.customerPrice, id));
    });
  }
}

function toDtos(tx: Transaction<Repositories>, items: readonly CustomerPrice[]): CustomerPriceDto[] {
  const numbers = tx.customers.numbers([...new Set(items.map((p) => p.customerId))]);
  const products = tx.products.byIds([...new Set(items.map((p) => p.productId))]);
  const today = dateOf(tx.now);
  return items.map((p) => {
    const product = products.get(p.productId);
    return {
      id: p.id,
      customerId: p.customerId,
      customerNumber: numbers.get(p.customerId) ?? "",
      productId: p.productId,
      sku: product?.sku ?? "",
      unitPrice: p.unitPrice,
      basePrice: product?.basePrice ?? 0,
      validFrom: p.validFrom,
      validTo: p.validTo,
      isValidToday: p.isValidOn(today),
      createdAt: p.createdAt,
    };
  });
}

function dto(tx: Transaction<Repositories>, customerPrice: CustomerPrice): CustomerPriceDto {
  return toDtos(tx, [customerPrice])[0]!;
}
