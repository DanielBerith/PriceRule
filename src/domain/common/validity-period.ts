import type { DateOnly } from "./dates.js";
import { BusinessRuleError } from "./errors.js";

/** The days something applies, from the first up to and including the last; open-ended without an end. */
export class ValidityPeriod {
  readonly from: DateOnly;
  readonly to: DateOnly | null;

  constructor(from: DateOnly, to: DateOnly | null) {
    if (to !== null && to < from) {
      throw new BusinessRuleError("invalid_validity", "The end date cannot be before the start date.");
    }
    this.from = from;
    this.to = to;
  }

  contains(date: DateOnly): boolean {
    return date >= this.from && (this.to === null || date <= this.to);
  }

  overlaps(other: ValidityPeriod): boolean {
    return (other.to === null || this.from <= other.to) && (this.to === null || other.from <= this.to);
  }

  hasEndedBefore(date: DateOnly): boolean {
    return this.to !== null && this.to < date;
  }

  toString(): string {
    return this.to === null ? `from ${this.from} with no end date` : `from ${this.from} to ${this.to}`;
  }
}
