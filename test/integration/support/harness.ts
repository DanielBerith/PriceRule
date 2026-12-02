import { buildApp, type App } from "../../../src/api/app.js";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

/** Monday 16 March 2026, 09:00 UTC. */
export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
export const EventTypes = ["PriceListActivated", "PromotionStarted", "PromotionEnded"] as const;

export function day(offset: number): DateOnly {
  return addDays(Today, offset);
}

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: PriceApi;
  events: EventRecorder;
  close(): Promise<void>;
}

/** The API on an in-memory database with a clock that moves only when told to. The schedule job is not started. */
export async function startApp(options: { seed?: boolean; actor?: string } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  const events = new EventRecorder();
  if (options.seed) {
    await seedSampleData(app.uow, clock);
  }
  for (const type of EventTypes) {
    app.events.register(type, events.handle);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "user1");
  return { app, database, clock, client, api: new PriceApi(client), events, close: () => app.server.close() };
}

export interface PromotionOptions {
  value?: number;
  type?: "Percentage" | "FixedAmount";
  categoryId?: number;
  productIds?: number[];
  starts?: number;
  ends?: number;
  exclusive?: boolean;
  groupId?: number;
  minQuantity?: number;
}

/** A promotion request. The target follows from what is named: a category, products or neither. */
export function promotion(options: PromotionOptions = {}): Record<string, unknown> {
  return {
    code: uniqueCode("PROMO"),
    name: "Promotion",
    discountType: options.type ?? "Percentage",
    value: options.value ?? 10,
    startsOn: day(options.starts ?? 0),
    endsOn: day(options.ends ?? 30),
    target: options.categoryId !== undefined ? "Category" : options.productIds !== undefined ? "Products" : "AllProducts",
    isExclusive: options.exclusive ?? false,
    categoryId: options.categoryId ?? null,
    productIds: options.productIds ?? null,
    customerGroupId: options.groupId ?? null,
    minQuantity: options.minQuantity ?? null,
  };
}

type Breaks = [minQuantity: number, unitPrice: number][];

/** Sets records up through the API. Each gets a code of its own, so tests do not see each other's prices. */
export class PriceApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  as(actor: string): PriceApi {
    return new PriceApi(this.client.as(actor));
  }

  async category(): Promise<any> {
    return created(await this.client.post("/api/categories", { code: uniqueCode("CAT"), name: "Category" }));
  }

  async product(basePrice = 10, categoryId?: number): Promise<any> {
    const category = categoryId ?? (await this.category()).id;
    return created(await this.client.post("/api/products", { sku: uniqueCode("SKU"), name: "Product", categoryId: category, basePrice }));
  }

  async group(): Promise<any> {
    return created(await this.client.post("/api/customer-groups", { code: uniqueCode("GRP"), name: "Group" }));
  }

  async customer(groupId: number | null = null): Promise<any> {
    return created(await this.client.post("/api/customers", { number: uniqueCode("C"), name: "Customer 001", customerGroupId: groupId }));
  }

  /** A customer in a group of their own. */
  async groupCustomer(): Promise<any> {
    return this.customer((await this.group()).id);
  }

  postList(groupId: number | null, from: DateOnly, to: DateOnly | null = null, code?: string): Promise<ApiResponse> {
    return this.client.post("/api/price-lists", { code: code ?? uniqueCode("PL"), name: "Price list", customerGroupId: groupId, validFrom: from, validTo: to });
  }

  async list(groupId: number | null, from: DateOnly, to: DateOnly | null, ...prices: [productId: number, unitPrice: number][]): Promise<any> {
    let list = created(await this.postList(groupId, from, to));
    for (const [productId, unitPrice] of prices) {
      list = await this.setEntry(list.id, productId, unitPrice);
    }
    return list;
  }

  putEntry(listId: number, productId: number, unitPrice: number, breaks: Breaks = []): Promise<ApiResponse> {
    return this.client.put(`/api/price-lists/${listId}/entries/${productId}`, {
      unitPrice,
      breaks: breaks.map(([minQuantity, price]) => ({ minQuantity, unitPrice: price })),
    });
  }

  async setEntry(listId: number, productId: number, unitPrice: number, breaks: Breaks = []): Promise<any> {
    return ok(await this.putEntry(listId, productId, unitPrice, breaks));
  }

  async activateList(listId: number): Promise<any> {
    return ok(await this.client.post(`/api/price-lists/${listId}/activate`));
  }

  /** An active price list for a group (or the general one), from today with no end, holding the given prices. */
  async activeList(groupId: number | null, ...prices: [productId: number, unitPrice: number][]): Promise<any> {
    return this.activateList((await this.list(groupId, Today, null, ...prices)).id);
  }

  async createPromotion(request: Record<string, unknown>): Promise<any> {
    return created(await this.client.post("/api/promotions", request));
  }

  async publish(request: Record<string, unknown>): Promise<any> {
    return ok(await this.client.post(`/api/promotions/${(await this.createPromotion(request)).id}/activate`));
  }

  postQuote(customerId: number | null, date: DateOnly | null, ...lines: [productId: number, quantity: number][]): Promise<ApiResponse> {
    return this.client.post("/api/quotes", { customerId, date, lines: lines.map(([productId, quantity]) => ({ productId, quantity })) });
  }

  async quote(customerId: number | null, ...lines: [productId: number, quantity: number][]): Promise<any> {
    return ok(await this.postQuote(customerId, null, ...lines));
  }

  async page(url: string): Promise<any> {
    return ok(await this.client.get(url));
  }
}
