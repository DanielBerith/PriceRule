import { z } from "zod";
import { Customer } from "../../domain/customers/customer.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, object, optionalId, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

const customerShape = { name: text(Customer.NameMaxLength), customerGroupId: optionalId() };
export const createCustomerRequest = object({ number: code(Customer.NumberMaxLength), ...customerShape });
export const updateCustomerRequest = object(customerShape);
export const customerQuery = z.object({
  search: query.text(),
  customerGroupId: query.id(),
  hasGroup: query.boolean(),
  isActive: query.boolean(),
  ...pagingShape,
});

export interface CustomerDto {
  id: number;
  number: string;
  name: string;
  customerGroupId: number | null;
  customerGroupCode: string | null;
  isActive: boolean;
  createdAt: Date;
}

export class CustomerService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<CustomerDto> {
    const filter = parse(customerQuery, input, (raw, add) => {
      if (String(raw.hasGroup).toLowerCase() === "false" && raw.customerGroupId !== undefined && raw.customerGroupId !== "") {
        add("hasGroup", "Cannot be false together with customerGroupId.");
      }
    });
    return this.#uow.read((tx) => {
      const page = tx.customers.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): CustomerDto {
    return this.#uow.read((tx) => dto(tx, found(tx.customers.get(id), Entities.customer, id)));
  }

  create(actor: string, input: unknown): Promise<CustomerDto> {
    const request = parse(createCustomerRequest, input);
    return this.#uow.write(actor, (tx) => {
      ensureGroup(tx, request.customerGroupId);
      const customer = Customer.create(request.number, request.name, request.customerGroupId, tx.now);
      if (tx.customers.numberTaken(customer.number)) {
        throw new ConflictError(`Customer number ${customer.number} is already in use.`);
      }
      tx.customers.add(customer);
      tx.save();
      return dto(tx, customer);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<CustomerDto> {
    const request = parse(updateCustomerRequest, input);
    return this.#uow.write(actor, (tx) => {
      const customer = found(tx.customers.get(id), Entities.customer, id);
      ensureGroup(tx, request.customerGroupId);
      customer.update(request.name, request.customerGroupId);
      return dto(tx, customer);
    });
  }

  deactivate(actor: string, id: number): Promise<CustomerDto> {
    return this.#change(actor, id, (c) => c.deactivate());
  }

  activate(actor: string, id: number): Promise<CustomerDto> {
    return this.#change(actor, id, (c) => c.activate());
  }

  #change(actor: string, id: number, change: (customer: Customer) => void): Promise<CustomerDto> {
    return this.#uow.write(actor, (tx) => {
      const customer = found(tx.customers.get(id), Entities.customer, id);
      change(customer);
      return dto(tx, customer);
    });
  }
}

function ensureGroup(tx: Transaction<Repositories>, groupId: number | null): void {
  if (groupId !== null) {
    found(tx.customerGroups.get(groupId), Entities.customerGroup, groupId);
  }
}

function toDtos(tx: Transaction<Repositories>, items: readonly Customer[]): CustomerDto[] {
  const codes = tx.customerGroups.codes([...new Set(items.flatMap((c) => (c.customerGroupId === null ? [] : [c.customerGroupId])))]);
  return items.map((c) => ({
    id: c.id,
    number: c.number,
    name: c.name,
    customerGroupId: c.customerGroupId,
    customerGroupCode: c.customerGroupId === null ? null : (codes.get(c.customerGroupId) ?? null),
    isActive: c.isActive,
    createdAt: c.createdAt,
  }));
}

function dto(tx: Transaction<Repositories>, customer: Customer): CustomerDto {
  return toDtos(tx, [customer])[0]!;
}
