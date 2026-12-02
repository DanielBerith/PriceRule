import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { AppUnitOfWork, Repositories } from "../../application/repositories.js";
import type { Transaction } from "../../application/common/ports.js";
import { Category } from "../../domain/catalogue/category.js";
import { Product } from "../../domain/catalogue/product.js";
import { addDays, atTime, daysBetween, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ValidityPeriod } from "../../domain/common/validity-period.js";
import { Customer } from "../../domain/customers/customer.js";
import { CustomerGroup } from "../../domain/customers/customer-group.js";
import { CustomerPrice } from "../../domain/customers/customer-price.js";
import { PriceList } from "../../domain/price-lists/price-list.js";
import type { VolumeBreak } from "../../domain/price-lists/volume-breaks.js";
import { Promotion, type DiscountType } from "../../domain/promotions/promotion.js";

type Prices = [sku: string, unitPrice: number, breaks?: [number, number][]][];

interface PromotionSeed {
  code: string;
  name: string;
  type: DiscountType;
  value: number;
  starts: number;
  ends: number;
  exclusive: boolean;
  category?: string;
  products?: string[];
  group?: string;
  minQuantity?: number;
}

/** Loads sample data, dated relative to today, into an empty database. Returns false if data exists. */
export async function seedSampleData(uow: AppUnitOfWork, clock: Clock): Promise<boolean> {
  if (uow.read((tx) => tx.categories.list({}).totalCount) > 0) {
    return false;
  }
  const today = dateOf(clock.now());
  await uow.write(SystemActor, (tx) => new Seeder(tx, today).run());
  return true;
}

class Seeder {
  readonly #tx: Transaction<Repositories>;
  readonly #today: DateOnly;
  readonly #categories = new Map<string, Category>();
  readonly #products = new Map<string, Product>();
  readonly #groups = new Map<string, CustomerGroup>();
  readonly #customers = new Map<string, Customer>();

  constructor(tx: Transaction<Repositories>, today: DateOnly) {
    this.#tx = tx;
    this.#today = today;
  }

  run(): void {
    this.#catalogue();
    this.#customerData();
    this.#priceLists();
    this.#customerPrices();
    this.#promotions();
  }

  #catalogue(): void {
    for (const [code, name] of [
      ["TOOLS", "Hand tools"],
      ["FAST", "Fasteners"],
      ["SAFETY", "Safety equipment"],
      ["PAINT", "Paint and finishes"],
    ] as const) {
      this.#categories.set(code, this.#tx.categories.add(Category.create(code, name, this.#at(-180))));
    }
    this.#tx.save();
    for (const [sku, name, category, basePrice] of [
      ["TL-HAMMER", "Claw hammer", "TOOLS", 24],
      ["TL-DRILL", "Cordless drill", "TOOLS", 129],
      ["TL-SAW", "Hand saw", "TOOLS", 32],
      ["TL-LEVEL", "Spirit level", "TOOLS", 21],
      ["TL-PLANE", "Wood plane", "TOOLS", 35],
      ["FS-SCREW-100", "Wood screws, box of 100", "FAST", 6.5],
      ["FS-BOLT-50", "Hex bolts, box of 50", "FAST", 9.8],
      ["SF-GLOVES", "Work gloves", "SAFETY", 7.2],
      ["SF-HELMET", "Safety helmet", "SAFETY", 18.5],
      ["PT-WHITE-5L", "White paint, 5 litres", "PAINT", 42],
      ["PT-BRUSH", "Paint brush set", "PAINT", 12],
    ] as const) {
      const product = Product.create(sku, { name, categoryId: this.#category(category), basePrice }, this.#at(-180));
      this.#products.set(sku, this.#tx.products.add(product));
    }
    // Discontinued, so it can no longer be quoted.
    this.#products.get("TL-PLANE")?.deactivate();
    this.#tx.save();
  }

  #customerData(): void {
    for (const [code, name] of [
      ["TRADE", "Trade customers"],
      ["WHOLESALE", "Wholesale customers"],
      ["EDU", "Schools and colleges"],
    ] as const) {
      this.#groups.set(code, this.#tx.customerGroups.add(CustomerGroup.create(code, name, this.#at(-180))));
    }
    this.#tx.save();
    for (const [number, group] of [
      ["C-001", "TRADE"],
      ["C-002", "WHOLESALE"],
      ["C-003", null],
      ["C-004", "TRADE"],
      ["C-005", "EDU"],
      ["C-006", null],
    ] as const) {
      const customer = Customer.create(number, `Customer ${number.slice(2)}`, group === null ? null : this.#group(group), this.#at(-180));
      this.#customers.set(number, this.#tx.customers.add(customer));
    }
    this.#customers.get("C-006")?.deactivate();
    this.#tx.save();
  }

  #priceLists(): void {
    const activeGeneral: PriceList[] = [];
    const previous = this.#list("GEN-PREVIOUS", "General prices, previous period", null, -120, -31);
    this.#prices(previous, [
      ["TL-HAMMER", 21],
      ["TL-DRILL", 115],
      ["FS-SCREW-100", 5.6],
      ["SF-GLOVES", 6.5],
      ["PT-WHITE-5L", 38],
    ]);
    previous.activate(activeGeneral, this.#day(-121), "user1", this.#at(-121));
    previous.archive(this.#at(-30));
    activeGeneral.push(previous);

    // Brought to an end the day before the next list starts.
    const current = this.#list("GEN-CURRENT", "General prices", null, -30, null);
    this.#prices(current, [
      ["TL-HAMMER", 22, [[10, 20], [50, 18.5]]],
      ["TL-DRILL", 119, [[5, 112]]],
      ["TL-SAW", 30],
      ["FS-SCREW-100", 5.9, [[10, 5.4], [100, 4.9]]],
      ["FS-BOLT-50", 9.2, [[20, 8.5]]],
      ["SF-GLOVES", 6.8],
      ["SF-HELMET", 17.5],
      ["PT-WHITE-5L", 39, [[4, 36]]],
      ["PT-BRUSH", 11],
    ]);
    current.activate(activeGeneral, this.#day(-31), "user1", this.#at(-31));
    current.endOn(this.#day(29), this.#today);
    activeGeneral.push(current);

    const next = current.copyAs("GEN-NEXT", "General prices, next period", new ValidityPeriod(this.#day(30), null), this.#at(-2));
    this.#prices(next, [
      ["TL-HAMMER", 23, [[10, 21], [50, 19.5]]],
      ["PT-WHITE-5L", 41, [[4, 38]]],
    ]);
    next.activate(activeGeneral, this.#today, "user1", this.#at(-1));

    // Covers a few products; the rest fall back to the general list.
    const trade = this.#list("TRADE-2026", "Trade prices", "TRADE", -30, null);
    this.#prices(trade, [
      ["TL-HAMMER", 20],
      ["TL-DRILL", 110, [[5, 104]]],
      ["FS-SCREW-100", 5.2, [[50, 4.6]]],
      ["SF-GLOVES", 6],
    ]);
    trade.activate([], this.#day(-31), "user2", this.#at(-31));

    const wholesale = this.#list("WHOLESALE-2026", "Wholesale prices", "WHOLESALE", -60, 120);
    this.#prices(wholesale, [
      ["FS-SCREW-100", 4.8, [[100, 4.2], [500, 3.9]]],
      ["FS-BOLT-50", 8, [[100, 7.2]]],
      ["SF-GLOVES", 5.5, [[100, 4.9]]],
      ["SF-HELMET", 15],
    ]);
    wholesale.activate([], this.#day(-61), "user2", this.#at(-61));

    // Being prepared: a draft is never used for quotes.
    const draft = this.#list("WHOLESALE-NEXT", "Wholesale prices, next period", "WHOLESALE", 121, null);
    this.#prices(draft, [["FS-SCREW-100", 5, [[100, 4.4]]]]);

    for (const list of [previous, current, next, trade, wholesale, draft]) {
      this.#tx.priceLists.add(list);
    }
    this.#tx.save();
  }

  #customerPrices(): void {
    const agreed: CustomerPrice[] = [];
    for (const [customer, sku, unitPrice, from, to] of [
      ["C-004", "TL-DRILL", 99, -30, 60],
      ["C-004", "PT-WHITE-5L", 35, -120, -31],
      ["C-004", "PT-WHITE-5L", 34, 30, null],
      ["C-002", "SF-HELMET", 14, -10, null],
    ] as const) {
      const price = CustomerPrice.create(
        this.#customers.get(customer)?.id ?? 0,
        this.#product(sku),
        unitPrice,
        this.#period(from, to),
        agreed,
        this.#at(from - 1),
      );
      agreed.push(this.#tx.customerPrices.add(price));
    }
    this.#tx.save();
  }

  #promotions(): void {
    const seeds: PromotionSeed[] = [
      // Combinable: 10% off tools, 0.50 off gloves.
      { code: "SPRING-TOOLS", name: "Spring tools sale", type: "Percentage", value: 10, starts: -7, ends: 21, exclusive: false, category: "TOOLS" },
      { code: "GLOVES-050", name: "Gloves discount", type: "FixedAmount", value: 0.5, starts: -7, ends: 21, exclusive: false, products: ["SF-GLOVES"] },
      // Exclusive: 15% off safety beats the gloves discount; 5.00 off drills and saws beats 10% only on the cheaper saw.
      { code: "SAFETY-15", name: "Safety week", type: "Percentage", value: 15, starts: -3, ends: 10, exclusive: true, category: "SAFETY" },
      { code: "SAW-DRILL-5", name: "Saw and drill deal", type: "FixedAmount", value: 5, starts: -5, ends: 25, exclusive: true, products: ["TL-DRILL", "TL-SAW"] },
      // Limited to trade customers from 2 tins, and to 200 boxes of screws.
      {
        code: "TRADE-PAINT",
        name: "Trade paint offer",
        type: "FixedAmount",
        value: 5,
        starts: -14,
        ends: 45,
        exclusive: false,
        products: ["PT-WHITE-5L"],
        group: "TRADE",
        minQuantity: 2,
      },
      { code: "BULK-SCREWS", name: "Bulk screws", type: "Percentage", value: 8, starts: -20, ends: 40, exclusive: false, products: ["FS-SCREW-100"], minQuantity: 200 },
      // Scheduled, ended, cancelled and draft.
      { code: "SUMMER-PAINT", name: "Summer paint sale", type: "Percentage", value: 20, starts: 10, ends: 40, exclusive: true, category: "PAINT" },
      { code: "WINTER-SALE", name: "Winter sale", type: "Percentage", value: 12, starts: -60, ends: -40, exclusive: false },
      { code: "SAW-CLEARANCE", name: "Saw clearance", type: "Percentage", value: 30, starts: -14, ends: 14, exclusive: true, products: ["TL-SAW"] },
      { code: "BRUSH-2", name: "Brush offer", type: "FixedAmount", value: 2, starts: 0, ends: 30, exclusive: false, products: ["PT-BRUSH"] },
    ];
    const byCode = new Map<string, Promotion>();
    for (const seed of seeds) {
      const target = seed.category ? "Category" : seed.products ? "Products" : "AllProducts";
      const terms = {
        name: seed.name,
        discountType: seed.type,
        value: seed.value,
        startsOn: this.#day(seed.starts),
        endsOn: this.#day(seed.ends),
        isExclusive: seed.exclusive,
        target,
        categoryId: seed.category ? this.#category(seed.category) : null,
        productIds: (seed.products ?? []).map((sku) => this.#product(sku)),
        customerGroupId: seed.group ? this.#group(seed.group) : null,
        minQuantity: seed.minQuantity ?? 1,
      } as const;
      byCode.set(seed.code, Promotion.create(seed.code, terms, this.#at(seed.starts - 10)));
    }
    const promotion = (code: string): Promotion => byCode.get(code)!;
    for (const code of ["SPRING-TOOLS", "GLOVES-050", "SAFETY-15", "SAW-DRILL-5", "TRADE-PAINT", "BULK-SCREWS", "SAW-CLEARANCE"]) {
      const starts = daysBetween(this.#today, promotion(code).startsOn);
      promotion(code).activate(this.#day(starts), "user2", this.#at(starts));
    }
    promotion("SUMMER-PAINT").activate(this.#today, "user2", this.#at(-1));
    promotion("WINTER-SALE").activate(this.#day(-61), "user2", this.#at(-61));
    promotion("WINTER-SALE").start(this.#day(-60), this.#at(-60));
    promotion("WINTER-SALE").end(this.#day(-39), this.#at(-39));
    promotion("SAW-CLEARANCE").cancel("user3", "Stock sold out", this.#at(-2));
    for (const item of byCode.values()) {
      this.#tx.promotions.add(item);
    }
    this.#tx.save();
  }

  #list(code: string, name: string, group: string | null, from: number, to: number | null): PriceList {
    return PriceList.create(code, name, group === null ? null : this.#group(group), this.#period(from, to), this.#at(from - 5));
  }

  #prices(list: PriceList, prices: Prices): void {
    for (const [sku, unitPrice, breaks = []] of prices) {
      list.setEntry(
        this.#product(sku),
        unitPrice,
        breaks.map(([minQuantity, price]): VolumeBreak => ({ minQuantity, unitPrice: price })),
      );
    }
  }

  #period(from: number, to: number | null): ValidityPeriod {
    return new ValidityPeriod(this.#day(from), to === null ? null : this.#day(to));
  }

  #day(offset: number): DateOnly {
    return addDays(this.#today, offset);
  }

  #at(offset: number): Date {
    return atTime(this.#day(offset), 9);
  }

  #category(code: string): number {
    return this.#categories.get(code)?.id ?? 0;
  }

  #product(sku: string): number {
    return this.#products.get(sku)?.id ?? 0;
  }

  #group(code: string): number {
    return this.#groups.get(code)?.id ?? 0;
  }
}
