import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";

export interface ProductDetails {
  name: string;
  categoryId: number;
  basePrice: number;
}

export interface ProductState extends ProductDetails {
  id: number;
  version: number;
  sku: string;
  isActive: boolean;
  createdAt: Date;
}

/** Its base price is the price of last resort, used when no price list or customer price covers it. */
export class Product extends AggregateRoot {
  static readonly SkuMaxLength = 30;
  static readonly NameMaxLength = 150;

  readonly sku: string;
  readonly createdAt: Date;
  #details: ProductDetails;
  #isActive: boolean;

  private constructor(state: ProductState) {
    super(state.id, state.version);
    this.sku = state.sku;
    this.createdAt = state.createdAt;
    this.#details = { name: state.name, categoryId: state.categoryId, basePrice: state.basePrice };
    this.#isActive = state.isActive;
  }

  static create(sku: string, details: ProductDetails, now: Date): Product {
    return new Product({
      id: 0,
      version: 0,
      sku: Guard.code(sku, "SKU", Product.SkuMaxLength),
      ...checked(details),
      isActive: true,
      createdAt: now,
    });
  }

  static restore(state: ProductState): Product {
    return new Product(state);
  }

  get name(): string {
    return this.#details.name;
  }

  get categoryId(): number {
    return this.#details.categoryId;
  }

  get basePrice(): number {
    return this.#details.basePrice;
  }

  get isActive(): boolean {
    return this.#isActive;
  }

  update(details: ProductDetails): void {
    this.#details = checked(details);
  }

  deactivate(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("product_already_inactive", `Product ${this.sku} is already inactive.`);
    }
    this.#isActive = false;
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("product_already_active", `Product ${this.sku} is already active.`);
    }
    this.#isActive = true;
  }

  ensureActive(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("product_inactive", `Product ${this.sku} is inactive and cannot be priced.`);
    }
  }
}

function checked(details: ProductDetails): ProductDetails {
  return {
    name: Guard.text(details.name, "Name", Product.NameMaxLength),
    categoryId: details.categoryId,
    basePrice: Money.price(details.basePrice, "The base price"),
  };
}
