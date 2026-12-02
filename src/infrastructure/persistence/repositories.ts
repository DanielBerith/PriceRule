import { and, asc, count, desc, eq, gte, inArray, isNotNull, isNull, lte, or, sql, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  CodedRepository,
  CustomerFilter,
  CustomerPriceFilter,
  CustomerPriceRepository,
  CustomerRepository,
  PriceListFilter,
  PriceListRepository,
  ProductFilter,
  ProductRepository,
  PromotionFilter,
  PromotionRepository,
  Repositories,
  SearchFilter,
} from "../../application/repositories.js";
import type { Category } from "../../domain/catalogue/category.js";
import type { Product } from "../../domain/catalogue/product.js";
import type { SQLiteColumn } from "drizzle-orm/sqlite-core";
import type { DateOnly } from "../../domain/common/dates.js";
import type { Customer } from "../../domain/customers/customer.js";
import type { CustomerGroup } from "../../domain/customers/customer-group.js";
import type { CustomerPrice } from "../../domain/customers/customer-price.js";
import type { PriceList } from "../../domain/price-lists/price-list.js";
import type { Promotion } from "../../domain/promotions/promotion.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  categoryMapping,
  customerGroupMapping,
  customerMapping,
  customerPriceMapping,
  priceListMapping,
  productMapping,
  promotionMapping,
  restoreCategory,
  restoreCustomer,
  restoreCustomerGroup,
  restoreCustomerPrice,
  restorePriceList,
  restoreProduct,
  restorePromotion,
} from "./mappings.js";
import { contains, countRows, groupBy, Repository } from "./repository.js";
import { categories, customerGroups, customerPrices, customers, priceListEntries, priceLists, products, promotions } from "./schema.js";
import type { RepositoryContext } from "./unit-of-work.js";

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

function validOn(from: SQLiteColumn, to: SQLiteColumn, date: DateOnly): SQL | undefined {
  return and(lte(from, date), or(isNull(to), gte(to, date)));
}

export class SqliteCategoryRepository extends Repository<Category> implements CodedRepository<Category> {
  protected readonly mapping = categoryMapping;

  get(id: number): Category | undefined {
    const row = this.db.select().from(categories).where(eq(categories.id, id)).get();
    return row ? this.loaded(row.id, () => restoreCategory(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, categories, eq(categories.code, code)) > 0;
  }

  list(filter: SearchFilter): Paged<Category> {
    const condition = filter.search ? or(contains(categories.code, filter.search), contains(categories.name, filter.search)) : undefined;
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(categories).where(condition).orderBy(asc(categories.code)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreCategory(row))),
      page,
      size,
      countRows(this.db, categories, condition),
    );
  }

  codes(ids: readonly number[]): Map<number, string> {
    if (ids.length === 0) {
      return new Map();
    }
    const rows = this.db.select({ id: categories.id, code: categories.code }).from(categories).where(inArray(categories.id, [...ids])).all();
    return new Map(rows.map((r) => [r.id, r.code]));
  }
}

export class SqliteCustomerGroupRepository extends Repository<CustomerGroup> implements CodedRepository<CustomerGroup> {
  protected readonly mapping = customerGroupMapping;

  get(id: number): CustomerGroup | undefined {
    const row = this.db.select().from(customerGroups).where(eq(customerGroups.id, id)).get();
    return row ? this.loaded(row.id, () => restoreCustomerGroup(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, customerGroups, eq(customerGroups.code, code)) > 0;
  }

  list(filter: SearchFilter): Paged<CustomerGroup> {
    const condition = filter.search ? or(contains(customerGroups.code, filter.search), contains(customerGroups.name, filter.search)) : undefined;
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(customerGroups).where(condition).orderBy(asc(customerGroups.code)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreCustomerGroup(row))),
      page,
      size,
      countRows(this.db, customerGroups, condition),
    );
  }

  codes(ids: readonly number[]): Map<number, string> {
    if (ids.length === 0) {
      return new Map();
    }
    const rows = this.db.select({ id: customerGroups.id, code: customerGroups.code }).from(customerGroups).where(inArray(customerGroups.id, [...ids])).all();
    return new Map(rows.map((r) => [r.id, r.code]));
  }
}

export class SqliteProductRepository extends Repository<Product> implements ProductRepository {
  protected readonly mapping = productMapping;

  get(id: number): Product | undefined {
    const row = this.db.select().from(products).where(eq(products.id, id)).get();
    return row ? this.loaded(row.id, () => restoreProduct(row)) : undefined;
  }

  skuTaken(sku: string): boolean {
    return countRows(this.db, products, eq(products.sku, sku)) > 0;
  }

  list(filter: ProductFilter): Paged<Product> {
    const condition = where([
      filter.search ? or(contains(products.sku, filter.search), contains(products.name, filter.search)) : undefined,
      filter.categoryId === undefined ? undefined : eq(products.categoryId, filter.categoryId),
      filter.isActive === undefined ? undefined : eq(products.isActive, filter.isActive),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(products).where(condition).orderBy(asc(products.sku)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreProduct(row))),
      page,
      size,
      countRows(this.db, products, condition),
    );
  }

  byIds(ids: readonly number[]): Map<number, Product> {
    if (ids.length === 0) {
      return new Map();
    }
    const rows = this.db.select().from(products).where(inArray(products.id, [...ids])).all();
    return new Map(rows.map((row) => [row.id, this.loaded(row.id, () => restoreProduct(row))]));
  }

  bySkus(skus: readonly string[]): Map<string, Product> {
    if (skus.length === 0) {
      return new Map();
    }
    const rows = this.db.select().from(products).where(inArray(products.sku, [...skus])).all();
    return new Map(rows.map((row) => [row.sku, this.loaded(row.id, () => restoreProduct(row))]));
  }

  countByCategory(categoryIds: readonly number[]): Map<number, number> {
    if (categoryIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ key: products.categoryId, value: count() })
      .from(products)
      .where(inArray(products.categoryId, [...categoryIds]))
      .groupBy(products.categoryId)
      .all();
    return new Map(rows.map((r) => [r.key, r.value]));
  }
}

export class SqliteCustomerRepository extends Repository<Customer> implements CustomerRepository {
  protected readonly mapping = customerMapping;

  get(id: number): Customer | undefined {
    const row = this.db.select().from(customers).where(eq(customers.id, id)).get();
    return row ? this.loaded(row.id, () => restoreCustomer(row)) : undefined;
  }

  numberTaken(number: string): boolean {
    return countRows(this.db, customers, eq(customers.number, number)) > 0;
  }

  list(filter: CustomerFilter): Paged<Customer> {
    const condition = where([
      filter.search ? or(contains(customers.number, filter.search), contains(customers.name, filter.search)) : undefined,
      filter.customerGroupId === undefined ? undefined : eq(customers.customerGroupId, filter.customerGroupId),
      filter.hasGroup === undefined ? undefined : filter.hasGroup ? isNotNull(customers.customerGroupId) : isNull(customers.customerGroupId),
      filter.isActive === undefined ? undefined : eq(customers.isActive, filter.isActive),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(customers).where(condition).orderBy(asc(customers.number)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreCustomer(row))),
      page,
      size,
      countRows(this.db, customers, condition),
    );
  }

  numbers(ids: readonly number[]): Map<number, string> {
    if (ids.length === 0) {
      return new Map();
    }
    const rows = this.db.select({ id: customers.id, number: customers.number }).from(customers).where(inArray(customers.id, [...ids])).all();
    return new Map(rows.map((r) => [r.id, r.number]));
  }

  countByGroup(groupIds: readonly number[]): Map<number, number> {
    if (groupIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ key: customers.customerGroupId, value: count() })
      .from(customers)
      .where(inArray(customers.customerGroupId, [...groupIds]))
      .groupBy(customers.customerGroupId)
      .all();
    return new Map(rows.map((r) => [r.key ?? 0, r.value]));
  }
}

export class SqliteCustomerPriceRepository extends Repository<CustomerPrice> implements CustomerPriceRepository {
  protected readonly mapping = customerPriceMapping;

  get(id: number): CustomerPrice | undefined {
    const row = this.db.select().from(customerPrices).where(eq(customerPrices.id, id)).get();
    return row ? this.loaded(row.id, () => restoreCustomerPrice(row)) : undefined;
  }

  of(customerId: number, productId: number): CustomerPrice[] {
    return this.#select(and(eq(customerPrices.customerId, customerId), eq(customerPrices.productId, productId)));
  }

  validOn(customerId: number, productIds: readonly number[], date: DateOnly): CustomerPrice[] {
    if (productIds.length === 0) {
      return [];
    }
    return this.#select(
      and(eq(customerPrices.customerId, customerId), inArray(customerPrices.productId, [...productIds]), validOn(customerPrices.validFrom, customerPrices.validTo, date)),
    );
  }

  list(filter: CustomerPriceFilter): Paged<CustomerPrice> {
    const condition = where([
      filter.customerId === undefined ? undefined : eq(customerPrices.customerId, filter.customerId),
      filter.productId === undefined ? undefined : eq(customerPrices.productId, filter.productId),
      filter.validOn === undefined ? undefined : validOn(customerPrices.validFrom, customerPrices.validTo, filter.validOn),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(customerPrices)
      .where(condition)
      .orderBy(asc(customerPrices.customerId), asc(customerPrices.productId), asc(customerPrices.validFrom))
      .limit(size)
      .offset(offset)
      .all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreCustomerPrice(row))),
      page,
      size,
      countRows(this.db, customerPrices, condition),
    );
  }

  #select(condition: SQL | undefined): CustomerPrice[] {
    return this.db
      .select()
      .from(customerPrices)
      .where(condition)
      .orderBy(asc(customerPrices.validFrom), asc(customerPrices.id))
      .all()
      .map((row) => this.loaded(row.id, () => restoreCustomerPrice(row)));
  }
}

export class SqlitePriceListRepository extends Repository<PriceList> implements PriceListRepository {
  protected readonly mapping = priceListMapping;

  get(id: number): PriceList | undefined {
    return this.#restore(this.db.select().from(priceLists).where(eq(priceLists.id, id)).all())[0];
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, priceLists, eq(priceLists.code, code)) > 0;
  }

  list(filter: PriceListFilter): Paged<PriceList> {
    const condition = where([
      filter.search ? or(contains(priceLists.code, filter.search), contains(priceLists.name, filter.search)) : undefined,
      filter.customerGroupId === undefined ? undefined : eq(priceLists.customerGroupId, filter.customerGroupId),
      filter.isGeneral === undefined ? undefined : filter.isGeneral ? isNull(priceLists.customerGroupId) : isNotNull(priceLists.customerGroupId),
      filter.status === undefined ? undefined : eq(priceLists.status, filter.status),
      filter.inForceOn === undefined ? undefined : and(eq(priceLists.status, "Active"), validOn(priceLists.validFrom, priceLists.validTo, filter.inForceOn)),
      filter.productId === undefined
        ? undefined
        : inArray(priceLists.id, this.db.select({ id: priceListEntries.priceListId }).from(priceListEntries).where(eq(priceListEntries.productId, filter.productId))),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(priceLists)
      .where(condition)
      .orderBy(sql`${priceLists.customerGroupId} IS NOT NULL`, asc(priceLists.customerGroupId), desc(priceLists.validFrom), asc(priceLists.code))
      .limit(size)
      .offset(offset)
      .all();
    return paged(this.#restore(rows), page, size, countRows(this.db, priceLists, condition));
  }

  active(customerGroupId: number | null): PriceList[] {
    return this.#restore(
      this.db
        .select()
        .from(priceLists)
        .where(and(eq(priceLists.status, "Active"), this.#forGroup(customerGroupId)))
        .orderBy(asc(priceLists.validFrom))
        .all(),
    );
  }

  inForce(date: DateOnly, customerGroupId: number | null): PriceList | undefined {
    const rows = this.db
      .select()
      .from(priceLists)
      .where(and(eq(priceLists.status, "Active"), this.#forGroup(customerGroupId), validOn(priceLists.validFrom, priceLists.validTo, date)))
      .orderBy(asc(priceLists.id))
      .limit(1)
      .all();
    return this.#restore(rows)[0];
  }

  #forGroup(customerGroupId: number | null): SQL {
    return customerGroupId === null ? isNull(priceLists.customerGroupId) : eq(priceLists.customerGroupId, customerGroupId);
  }

  #restore(rows: readonly (typeof priceLists.$inferSelect)[]): PriceList[] {
    if (rows.length === 0) {
      return [];
    }
    const entries = groupBy(
      this.db
        .select()
        .from(priceListEntries)
        .where(
          inArray(
            priceListEntries.priceListId,
            rows.map((r) => r.id),
          ),
        )
        .orderBy(asc(priceListEntries.id))
        .all(),
      (e) => e.priceListId,
    );
    return rows.map((row) => this.loaded(row.id, () => restorePriceList(row, entries.get(row.id) ?? [])));
  }
}

export class SqlitePromotionRepository extends Repository<Promotion> implements PromotionRepository {
  protected readonly mapping = promotionMapping;

  get(id: number): Promotion | undefined {
    const row = this.db.select().from(promotions).where(eq(promotions.id, id)).get();
    return row ? this.loaded(row.id, () => restorePromotion(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, promotions, eq(promotions.code, code)) > 0;
  }

  list(filter: PromotionFilter): Paged<Promotion> {
    const condition = where([
      filter.search ? or(contains(promotions.code, filter.search), contains(promotions.name, filter.search)) : undefined,
      filter.status === undefined ? undefined : eq(promotions.status, filter.status),
      filter.discountType === undefined ? undefined : eq(promotions.discountType, filter.discountType),
      filter.target === undefined ? undefined : eq(promotions.target, filter.target),
      filter.isExclusive === undefined ? undefined : eq(promotions.isExclusive, filter.isExclusive),
      filter.customerGroupId === undefined ? undefined : eq(promotions.customerGroupId, filter.customerGroupId),
      filter.categoryId === undefined ? undefined : eq(promotions.categoryId, filter.categoryId),
      filter.runsOn === undefined ? undefined : this.#appliesOn(filter.runsOn),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(promotions).where(condition).orderBy(desc(promotions.startsOn), asc(promotions.code)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restorePromotion(row))),
      page,
      size,
      countRows(this.db, promotions, condition),
    );
  }

  appliesOn(date: DateOnly): Promotion[] {
    return this.#select(this.#appliesOn(date));
  }

  due(today: DateOnly): Promotion[] {
    return this.#select(
      or(
        and(eq(promotions.status, "Scheduled"), lte(promotions.startsOn, today)),
        and(eq(promotions.status, "Running"), sql`${promotions.endsOn} < ${today}`),
      ),
    );
  }

  #appliesOn(date: DateOnly): SQL | undefined {
    return and(inArray(promotions.status, ["Scheduled", "Running", "Ended"]), lte(promotions.startsOn, date), gte(promotions.endsOn, date));
  }

  #select(condition: SQL | undefined): Promotion[] {
    return this.db
      .select()
      .from(promotions)
      .where(condition)
      .orderBy(asc(promotions.id))
      .all()
      .map((row) => this.loaded(row.id, () => restorePromotion(row)));
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    categories: new SqliteCategoryRepository(context),
    products: new SqliteProductRepository(context),
    customerGroups: new SqliteCustomerGroupRepository(context),
    customers: new SqliteCustomerRepository(context),
    customerPrices: new SqliteCustomerPriceRepository(context),
    priceLists: new SqlitePriceListRepository(context),
    promotions: new SqlitePromotionRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
