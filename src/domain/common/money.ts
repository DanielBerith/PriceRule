import { BusinessRuleError } from "./errors.js";
import { hasAtMostDecimals, round } from "./numbers.js";

/** Amounts in the one currency the engine prices in, kept to cents. */
export const Money = {
  MaxPrice: 1_000_000,
  Decimals: 2,

  round(amount: number): number {
    return round(amount, Money.Decimals);
  },

  /** A price must be more than 0 and at most the maximum, in whole cents. */
  price(value: number, field: string): number {
    if (!Number.isFinite(value) || value <= 0 || value > Money.MaxPrice) {
      throw new BusinessRuleError("invalid_price", `${field} must be more than 0 and at most ${Money.format(Money.MaxPrice)}.`);
    }
    if (!hasAtMostDecimals(value, Money.Decimals)) {
      throw new BusinessRuleError("invalid_price", `${field} can have at most ${Money.Decimals} decimals.`);
    }
    return value;
  },

  format(amount: number): string {
    return Money.round(amount).toFixed(Money.Decimals);
  },
};
