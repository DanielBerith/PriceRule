import { z } from "zod";
import { CustomerGroup } from "../../domain/customers/customer-group.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, object, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const createCustomerGroupRequest = object({ code: code(CustomerGroup.CodeMaxLength), name: text(CustomerGroup.NameMaxLength) });
export const renameCustomerGroupRequest = object({ name: text(CustomerGroup.NameMaxLength) });
export const customerGroupQuery = z.object({ search: query.text(), ...pagingShape });

export interface CustomerGroupDto {
  id: number;
  code: string;
  name: string;
  customerCount: number;
  createdAt: Date;
}

export class CustomerGroupService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<CustomerGroupDto> {
    const filter = parse(customerGroupQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.customerGroups.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): CustomerGroupDto {
    return this.#uow.read((tx) => dto(tx, found(tx.customerGroups.get(id), Entities.customerGroup, id)));
  }

  create(actor: string, input: unknown): Promise<CustomerGroupDto> {
    const request = parse(createCustomerGroupRequest, input);
    return this.#uow.write(actor, (tx) => {
      const group = CustomerGroup.create(request.code, request.name, tx.now);
      if (tx.customerGroups.codeTaken(group.code)) {
        throw new ConflictError(`Customer group code ${group.code} is already in use.`);
      }
      tx.customerGroups.add(group);
      tx.save();
      return dto(tx, group);
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<CustomerGroupDto> {
    const request = parse(renameCustomerGroupRequest, input);
    return this.#uow.write(actor, (tx) => {
      const group = found(tx.customerGroups.get(id), Entities.customerGroup, id);
      group.rename(request.name);
      return dto(tx, group);
    });
  }
}

function toDtos(tx: Transaction<Repositories>, items: readonly CustomerGroup[]): CustomerGroupDto[] {
  const counts = tx.customers.countByGroup(items.map((g) => g.id));
  return items.map((g) => ({ id: g.id, code: g.code, name: g.name, customerCount: counts.get(g.id) ?? 0, createdAt: g.createdAt }));
}

function dto(tx: Transaction<Repositories>, group: CustomerGroup): CustomerGroupDto {
  return toDtos(tx, [group])[0]!;
}
