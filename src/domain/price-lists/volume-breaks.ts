import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";

/** A lower unit price from minQuantity units on one order line. */
export interface VolumeBreak {
  minQuantity: number;
  unitPrice: number;
}

export const VolumeBreaks = {
  MaxBreaks: 10,
  MaxQuantity: 100_000,

  /** Returns the breaks by quantity. Each starts at 2 units or more and is cheaper than the price for fewer units. */
  validate(unitPrice: number, breaks: readonly VolumeBreak[]): VolumeBreak[] {
    const ordered = [...breaks].sort((a, b) => a.minQuantity - b.minQuantity).map((b) => ({ minQuantity: b.minQuantity, unitPrice: b.unitPrice }));
    if (ordered.length > VolumeBreaks.MaxBreaks) {
      throw new BusinessRuleError("too_many_breaks", `A price can have at most ${VolumeBreaks.MaxBreaks} volume breaks.`);
    }
    let previousPrice = unitPrice;
    let previousQuantity = 1;
    for (const item of ordered) {
      if (!Number.isInteger(item.minQuantity) || item.minQuantity < 2 || item.minQuantity > VolumeBreaks.MaxQuantity) {
        throw new BusinessRuleError("invalid_break_quantity", `A volume break starts at between 2 and ${VolumeBreaks.MaxQuantity} units.`);
      }
      if (item.minQuantity === previousQuantity) {
        throw new BusinessRuleError("duplicate_break", `There is more than one volume break from ${item.minQuantity} units.`);
      }
      Money.price(item.unitPrice, `The price from ${item.minQuantity} units`);
      if (item.unitPrice >= previousPrice) {
        throw new BusinessRuleError(
          "break_price_not_lower",
          `The price from ${item.minQuantity} units (${Money.format(item.unitPrice)}) must be lower than the price for fewer units (${Money.format(previousPrice)}).`,
        );
      }
      previousPrice = item.unitPrice;
      previousQuantity = item.minQuantity;
    }
    return ordered;
  },

  /** The break with the highest starting quantity the line reaches. */
  for(breaks: readonly VolumeBreak[], quantity: number): VolumeBreak | null {
    let applied: VolumeBreak | null = null;
    for (const item of breaks) {
      if (quantity >= item.minQuantity && (applied === null || item.minQuantity > applied.minQuantity)) {
        applied = item;
      }
    }
    return applied;
  },
};
