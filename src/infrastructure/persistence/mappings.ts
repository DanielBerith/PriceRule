import { Category } from "../../domain/catalogue/category.js";
import { Product } from "../../domain/catalogue/product.js";
import { Customer } from "../../domain/customers/customer.js";
import { CustomerGroup } from "../../domain/customers/customer-group.js";
import { CustomerPrice } from "../../domain/customers/customer-price.js";
import { PriceList, PriceListEntry, type PriceListStatus } from "../../domain/price-lists/price-list.js";
import { Promotion, type DiscountType, type PromotionStatus, type PromotionTarget } from "../../domain/promotions/promotion.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
import { categories, customerGroups, customerPrices, customers, priceListEntries, priceLists, products, promotions } from "./schema.js";

type CategoryRow = typeof categories.$inferSelect;
type ProductRow = typeof products.$inferSelect;
type GroupRow = typeof customerGroups.$inferSelect;
type CustomerRow = typeof customers.$inferSelect;
type CustomerPriceRow = typeof customerPrices.$inferSelect;
type PriceListRow = typeof priceLists.$inferSelect;
export type EntryRow = typeof priceListEntries.$inferSelect;
type PromotionRow = typeof promotions.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(text: string | null): Date | null {
  return text === null ? null : new Date(text);
}

export const categoryMapping: AggregateMapping<Category> = {
  entityType: "Category",
  table: categories,
  row: (c) => ({ code: c.code, name: c.name, createdAt: c.createdAt.toISOString() }),
};

export function restoreCategory(row: CategoryRow): Category {
  return Category.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const productMapping: AggregateMapping<Product> = {
  entityType: "Product",
  table: products,
  row: (p) => ({ sku: p.sku, name: p.name, categoryId: p.categoryId, basePrice: p.basePrice, isActive: p.isActive, createdAt: p.createdAt.toISOString() }),
};

export function restoreProduct(row: ProductRow): Product {
  return Product.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const customerGroupMapping: AggregateMapping<CustomerGroup> = {
  entityType: "CustomerGroup",
  table: customerGroups,
  row: (g) => ({ code: g.code, name: g.name, createdAt: g.createdAt.toISOString() }),
};

export function restoreCustomerGroup(row: GroupRow): CustomerGroup {
  return CustomerGroup.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const customerMapping: AggregateMapping<Customer> = {
  entityType: "Customer",
  table: customers,
  row: (c) => ({
    number: c.number,
    name: c.name,
    customerGroupId: c.customerGroupId,
    isActive: c.isActive,
    createdAt: c.createdAt.toISOString(),
  }),
};

export function restoreCustomer(row: CustomerRow): Customer {
  return Customer.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const customerPriceMapping: AggregateMapping<CustomerPrice> = {
  entityType: "CustomerPrice",
  table: customerPrices,
  row: (p) => ({
    customerId: p.customerId,
    productId: p.productId,
    unitPrice: p.unitPrice,
    validFrom: p.validFrom,
    validTo: p.validTo,
    createdAt: p.createdAt.toISOString(),
  }),
};

export function restoreCustomerPrice(row: CustomerPriceRow): CustomerPrice {
  return CustomerPrice.restore({ ...row, createdAt: new Date(row.createdAt) });
}

const entryMapping: ChildMapping<PriceList> = {
  entityType: "PriceListEntry",
  table: priceListEntries,
  rows: (list) =>
    list.entries.map((e) => ({
      entity: e,
      row: { priceListId: list.id, productId: e.productId, unitPrice: e.unitPrice, breaks: e.breaks.map((b) => ({ ...b })) },
    })),
};

export const priceListMapping: AggregateMapping<PriceList> = {
  entityType: "PriceList",
  table: priceLists,
  row: (l) => ({
    code: l.code,
    name: l.name,
    customerGroupId: l.customerGroupId,
    validFrom: l.validFrom,
    validTo: l.validTo,
    status: l.status,
    createdAt: l.createdAt.toISOString(),
    activatedBy: l.activatedBy,
    activatedAt: iso(l.activatedAt),
    archivedAt: iso(l.archivedAt),
  }),
  children: [entryMapping],
};

export function restorePriceList(row: PriceListRow, entries: readonly EntryRow[]): PriceList {
  return PriceList.restore(
    {
      ...row,
      status: row.status as PriceListStatus,
      createdAt: new Date(row.createdAt),
      activatedAt: moment(row.activatedAt),
      archivedAt: moment(row.archivedAt),
    },
    entries.map((e) => new PriceListEntry(e.id, e.productId, e.unitPrice, e.breaks)),
  );
}

export const promotionMapping: AggregateMapping<Promotion> = {
  entityType: "Promotion",
  table: promotions,
  row: (p) => {
    const s = p.state;
    return {
      code: p.code,
      name: s.name,
      discountType: s.discountType,
      value: s.value,
      startsOn: s.startsOn,
      endsOn: s.endsOn,
      isExclusive: s.isExclusive,
      target: s.target,
      categoryId: s.categoryId,
      productIds: [...s.productIds],
      customerGroupId: s.customerGroupId,
      minQuantity: s.minQuantity,
      status: s.status,
      createdAt: p.createdAt.toISOString(),
      activatedBy: s.activatedBy,
      activatedAt: iso(s.activatedAt),
      startedAt: iso(s.startedAt),
      endedAt: iso(s.endedAt),
      cancelledBy: s.cancelledBy,
      cancelledAt: iso(s.cancelledAt),
      cancellationReason: s.cancellationReason,
    };
  },
};

export function restorePromotion(row: PromotionRow): Promotion {
  return Promotion.restore({
    ...row,
    discountType: row.discountType as DiscountType,
    target: row.target as PromotionTarget,
    status: row.status as PromotionStatus,
    createdAt: new Date(row.createdAt),
    activatedAt: moment(row.activatedAt),
    startedAt: moment(row.startedAt),
    endedAt: moment(row.endedAt),
    cancelledAt: moment(row.cancelledAt),
  });
}
