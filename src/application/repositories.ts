import type { Category } from "../domain/catalogue/category.js";
import type { Product } from "../domain/catalogue/product.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { Customer } from "../domain/customers/customer.js";
import type { CustomerGroup } from "../domain/customers/customer-group.js";
import type { CustomerPrice } from "../domain/customers/customer-price.js";
import type { PriceList, PriceListStatus } from "../domain/price-lists/price-list.js";
import type { DiscountType, Promotion, PromotionStatus, PromotionTarget } from "../domain/promotions/promotion.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface SearchFilter extends PageRequest {
  search?: string | undefined;
}

export interface CodedRepository<T> {
  get(id: number): T | undefined;
  codeTaken(code: string): boolean;
  list(filter: SearchFilter): Paged<T>;
  codes(ids: readonly number[]): Map<number, string>;
  add(item: T): T;
}

export interface ProductFilter extends SearchFilter {
  categoryId?: number | undefined;
  isActive?: boolean | undefined;
}

export interface ProductRepository {
  get(id: number): Product | undefined;
  skuTaken(sku: string): boolean;
  list(filter: ProductFilter): Paged<Product>;
  byIds(ids: readonly number[]): Map<number, Product>;
  bySkus(skus: readonly string[]): Map<string, Product>;
  countByCategory(categoryIds: readonly number[]): Map<number, number>;
  add(product: Product): Product;
}

export interface CustomerFilter extends SearchFilter {
  customerGroupId?: number | undefined;
  hasGroup?: boolean | undefined;
  isActive?: boolean | undefined;
}

export interface CustomerRepository {
  get(id: number): Customer | undefined;
  numberTaken(number: string): boolean;
  list(filter: CustomerFilter): Paged<Customer>;
  numbers(ids: readonly number[]): Map<number, string>;
  countByGroup(groupIds: readonly number[]): Map<number, number>;
  add(customer: Customer): Customer;
}

export interface CustomerPriceFilter extends PageRequest {
  customerId?: number | undefined;
  productId?: number | undefined;
  validOn?: DateOnly | undefined;
}

export interface CustomerPriceRepository {
  get(id: number): CustomerPrice | undefined;
  of(customerId: number, productId: number): CustomerPrice[];
  /** The customer's prices for the products that apply on the date. */
  validOn(customerId: number, productIds: readonly number[], date: DateOnly): CustomerPrice[];
  list(filter: CustomerPriceFilter): Paged<CustomerPrice>;
  add(price: CustomerPrice): CustomerPrice;
  remove(price: CustomerPrice): void;
}

export interface PriceListFilter extends SearchFilter {
  customerGroupId?: number | undefined;
  isGeneral?: boolean | undefined;
  status?: PriceListStatus | undefined;
  inForceOn?: DateOnly | undefined;
  productId?: number | undefined;
}

export interface PriceListRepository {
  get(id: number): PriceList | undefined;
  codeTaken(code: string): boolean;
  list(filter: PriceListFilter): Paged<PriceList>;
  /** The active lists for every customer (null) or for one group. */
  active(customerGroupId: number | null): PriceList[];
  inForce(date: DateOnly, customerGroupId: number | null): PriceList | undefined;
  add(list: PriceList): PriceList;
}

export interface PromotionFilter extends SearchFilter {
  status?: PromotionStatus | undefined;
  discountType?: DiscountType | undefined;
  target?: PromotionTarget | undefined;
  isExclusive?: boolean | undefined;
  customerGroupId?: number | undefined;
  categoryId?: number | undefined;
  runsOn?: DateOnly | undefined;
}

export interface PromotionRepository {
  get(id: number): Promotion | undefined;
  codeTaken(code: string): boolean;
  list(filter: PromotionFilter): Paged<Promotion>;
  /** Published, not cancelled, and running on the date. */
  appliesOn(date: DateOnly): Promotion[];
  /** Scheduled promotions whose first day has come and running ones whose last day has passed. */
  due(today: DateOnly): Promotion[];
  add(promotion: Promotion): Promotion;
}

export interface Repositories extends AuditRepositories {
  categories: CodedRepository<Category>;
  products: ProductRepository;
  customerGroups: CodedRepository<CustomerGroup>;
  customers: CustomerRepository;
  customerPrices: CustomerPriceRepository;
  priceLists: PriceListRepository;
  promotions: PromotionRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
