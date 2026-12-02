import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";
import { ValidityPeriod } from "../common/validity-period.js";

export interface CustomerPriceState {
  id: number;
  version: number;
  customerId: number;
  productId: number;
  unitPrice: number;
  validFrom: DateOnly;
  validTo: DateOnly | null;
  createdAt: Date;
}

/**
 * A price agreed with one customer for one product for a period. It takes precedence over every price list and is
 * net: volume breaks and promotions do not apply to it.
 */
export class CustomerPrice extends AggregateRoot {
  readonly customerId: number;
  readonly productId: number;
  readonly createdAt: Date;
  #unitPrice: number;
  #period: ValidityPeriod;

  private constructor(state: CustomerPriceState) {
    super(state.id, state.version);
    this.customerId = state.customerId;
    this.productId = state.productId;
    this.createdAt = state.createdAt;
    this.#unitPrice = state.unitPrice;
    this.#period = new ValidityPeriod(state.validFrom, state.validTo);
  }

  static create(
    customerId: number,
    productId: number,
    unitPrice: number,
    period: ValidityPeriod,
    existing: readonly CustomerPrice[],
    now: Date,
  ): CustomerPrice {
    const price = new CustomerPrice({ id: 0, version: 0, customerId, productId, unitPrice: 0, validFrom: period.from, validTo: period.to, createdAt: now });
    price.change(unitPrice, period, existing);
    return price;
  }

  static restore(state: CustomerPriceState): CustomerPrice {
    return new CustomerPrice(state);
  }

  get unitPrice(): number {
    return this.#unitPrice;
  }

  get period(): ValidityPeriod {
    return this.#period;
  }

  get validFrom(): DateOnly {
    return this.#period.from;
  }

  get validTo(): DateOnly | null {
    return this.#period.to;
  }

  isValidOn(date: DateOnly): boolean {
    return this.#period.contains(date);
  }

  /** The new period must not overlap another price for the same customer and product. */
  change(unitPrice: number, period: ValidityPeriod, existing: readonly CustomerPrice[]): void {
    const clash = existing
      .filter((p) => p !== this && (this.isNew || p.id !== this.id))
      .filter((p) => p.customerId === this.customerId && p.productId === this.productId && p.period.overlaps(period))
      .sort((a, b) => a.validFrom.localeCompare(b.validFrom))[0];
    if (clash) {
      throw new BusinessRuleError("customer_price_overlap", `Customer price ${clash.id} for the same customer and product already applies ${clash.period}.`);
    }
    this.#unitPrice = Money.price(unitPrice, "The unit price");
    this.#period = period;
  }
}
