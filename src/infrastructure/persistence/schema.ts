import { index, integer, real, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

export const categories = sqliteTable("categories", {
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  code: text("code").notNull().unique(),
  name: text("name").notNull(),
  createdAt: text("created_at").notNull(),
});

export const products = sqliteTable(
  "products",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    sku: text("sku").notNull().unique(),
    name: text("name").notNull(),
    categoryId: integer("category_id")
      .notNull()
      .references(() => categories.id),
    basePrice: real("base_price").notNull(),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [index("ix_products_category").on(t.categoryId)],
);

export const customerGroups = sqliteTable("customer_groups", {
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  code: text("code").notNull().unique(),
  name: text("name").notNull(),
  createdAt: text("created_at").notNull(),
});

export const customers = sqliteTable(
  "customers",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    number: text("number").notNull().unique(),
    name: text("name").notNull(),
    customerGroupId: integer("customer_group_id").references(() => customerGroups.id),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [index("ix_customers_group").on(t.customerGroupId)],
);

export const customerPrices = sqliteTable(
  "customer_prices",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    customerId: integer("customer_id")
      .notNull()
      .references(() => customers.id),
    productId: integer("product_id")
      .notNull()
      .references(() => products.id),
    unitPrice: real("unit_price").notNull(),
    validFrom: text("valid_from").notNull(),
    validTo: text("valid_to"),
    createdAt: text("created_at").notNull(),
  },
  (t) => [index("ix_customer_prices_customer_product").on(t.customerId, t.productId), index("ix_customer_prices_product").on(t.productId)],
);

export const priceLists = sqliteTable(
  "price_lists",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull().unique(),
    name: text("name").notNull(),
    customerGroupId: integer("customer_group_id").references(() => customerGroups.id),
    validFrom: text("valid_from").notNull(),
    validTo: text("valid_to"),
    status: text("status").notNull(),
    createdAt: text("created_at").notNull(),
    activatedBy: text("activated_by"),
    activatedAt: text("activated_at"),
    archivedAt: text("archived_at"),
  },
  (t) => [index("ix_price_lists_group_status").on(t.customerGroupId, t.status)],
);

export const priceListEntries = sqliteTable(
  "price_list_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    priceListId: integer("price_list_id")
      .notNull()
      .references(() => priceLists.id, { onDelete: "cascade" }),
    productId: integer("product_id")
      .notNull()
      .references(() => products.id),
    unitPrice: real("unit_price").notNull(),
    breaks: text("breaks", { mode: "json" }).notNull().$type<{ minQuantity: number; unitPrice: number }[]>(),
  },
  (t) => [uniqueIndex("ux_price_list_entries_list_product").on(t.priceListId, t.productId), index("ix_price_list_entries_product").on(t.productId)],
);

export const promotions = sqliteTable(
  "promotions",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull().unique(),
    name: text("name").notNull(),
    discountType: text("discount_type").notNull(),
    value: real("value").notNull(),
    startsOn: text("starts_on").notNull(),
    endsOn: text("ends_on").notNull(),
    isExclusive: integer("is_exclusive", { mode: "boolean" }).notNull(),
    target: text("target").notNull(),
    categoryId: integer("category_id").references(() => categories.id),
    productIds: text("product_ids", { mode: "json" }).notNull().$type<number[]>(),
    customerGroupId: integer("customer_group_id").references(() => customerGroups.id),
    minQuantity: integer("min_quantity").notNull(),
    status: text("status").notNull(),
    createdAt: text("created_at").notNull(),
    activatedBy: text("activated_by"),
    activatedAt: text("activated_at"),
    startedAt: text("started_at"),
    endedAt: text("ended_at"),
    cancelledBy: text("cancelled_by"),
    cancelledAt: text("cancelled_at"),
    cancellationReason: text("cancellation_reason"),
  },
  (t) => [index("ix_promotions_status").on(t.status), index("ix_promotions_dates").on(t.startsOn, t.endsOn)],
);
