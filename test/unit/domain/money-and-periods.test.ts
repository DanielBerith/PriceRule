import { describe, expect, it } from "vitest";
import { Money } from "../../../src/domain/common/money.js";
import { ValidityPeriod } from "../../../src/domain/common/validity-period.js";
import { VolumeBreaks } from "../../../src/domain/price-lists/volume-breaks.js";
import { codeOf, day, from, period, ruleError, Today } from "../support/test-data.js";

describe("money", () => {
  it.each([
    [0.125, 0.13],
    [0.124, 0.12],
    [2.005, 2.01],
    [-0.125, -0.13],
  ])("rounds %s to cents with halves away from zero", (amount, expected) => {
    expect(Money.round(amount)).toBe(expected);
  });

  it.each([0, -1, 1_000_000.01])("refuses a price of %s", (value) => {
    const error = ruleError(() => Money.price(value, "The price"));
    expect(error.code).toBe("invalid_price");
    expect(error.message).toBe("The price must be more than 0 and at most 1000000.00.");
  });

  it("keeps prices in whole cents", () => {
    expect(ruleError(() => Money.price(1.005, "The price")).message).toBe("The price can have at most 2 decimals.");
  });

  it("returns a valid price unchanged", () => {
    expect(Money.price(0.01, "The price")).toBe(0.01);
    expect(Money.price(Money.MaxPrice, "The price")).toBe(Money.MaxPrice);
  });

  it("formats with two decimals and a point", () => {
    expect(Money.format(1234.5)).toBe("1234.50");
  });
});

describe("validity periods", () => {
  it("cannot end before they start", () => {
    expect(codeOf(() => new ValidityPeriod(day(5), day(4)))).toBe("invalid_validity");
  });

  it("can start and end on the same day", () => {
    const oneDay = new ValidityPeriod(Today, Today);
    expect(oneDay.contains(Today)).toBe(true);
    expect(oneDay.contains(day(1))).toBe(false);
    expect(oneDay.contains(day(-1))).toBe(false);
  });

  it("include both ends", () => {
    const range = period(0, 10);
    expect(range.contains(day(0))).toBe(true);
    expect(range.contains(day(10))).toBe(true);
    expect(range.contains(day(11))).toBe(false);
  });

  it("run on indefinitely without an end", () => {
    const open = period(0);
    expect(open.contains(day(5000))).toBe(true);
    expect(open.contains(day(-1))).toBe(false);
  });

  it.each([
    [0, 10, 10, 20, true],
    [0, 10, 11, 20, false],
    [5, 6, 0, 10, true],
    [11, 20, 0, 10, false],
  ])("overlap when they share a day (%s-%s and %s-%s)", (from1, to1, from2, to2, overlaps) => {
    expect(period(from1, to1).overlaps(period(from2, to2))).toBe(overlaps);
    expect(period(from2, to2).overlaps(period(from1, to1))).toBe(overlaps);
  });

  it("overlap everything after their start when open-ended", () => {
    expect(period(0).overlaps(period(1000, 1001))).toBe(true);
    expect(period(0).overlaps(period(-10))).toBe(true);
    expect(period(0).overlaps(period(-10, -1))).toBe(false);
  });

  it("have ended only after their last day", () => {
    expect(period(-10, 0).hasEndedBefore(Today)).toBe(false);
    expect(period(-10, -1).hasEndedBefore(Today)).toBe(true);
    expect(period(-10).hasEndedBefore(Today)).toBe(false);
  });

  it("describe themselves for messages", () => {
    expect(period(0, 15).toString()).toBe("from 2026-03-16 to 2026-03-31");
    expect(period(0).toString()).toBe("from 2026-03-16 with no end date");
  });
});

describe("volume breaks", () => {
  it("come back ordered by quantity", () => {
    expect(VolumeBreaks.validate(10, [from(50, 8), from(10, 9)])).toEqual([from(10, 9), from(50, 8)]);
  });

  it("are optional", () => {
    expect(VolumeBreaks.validate(10, [])).toEqual([]);
  });

  it.each([1, 0, 100_001, 2.5])("start at between 2 and the maximum quantity, not %s", (quantity) => {
    expect(codeOf(() => VolumeBreaks.validate(10, [from(quantity, 9)]))).toBe("invalid_break_quantity");
  });

  it("cannot start twice at the same quantity", () => {
    const error = ruleError(() => VolumeBreaks.validate(10, [from(10, 9), from(10, 8)]));
    expect(error.code).toBe("duplicate_break");
    expect(error.message).toBe("There is more than one volume break from 10 units.");
  });

  it("are each cheaper than the price for fewer units", () => {
    const error = ruleError(() => VolumeBreaks.validate(10, [from(10, 9), from(50, 9)]));
    expect(error.code).toBe("break_price_not_lower");
    expect(error.message).toBe("The price from 50 units (9.00) must be lower than the price for fewer units (9.00).");
  });

  it("start cheaper than the unit price", () => {
    expect(codeOf(() => VolumeBreaks.validate(10, [from(10, 10)]))).toBe("break_price_not_lower");
  });

  it("have valid prices", () => {
    expect(codeOf(() => VolumeBreaks.validate(10, [from(10, 9.999)]))).toBe("invalid_price");
  });

  it("number at most ten per price", () => {
    const breaks = Array.from({ length: 11 }, (_, i) => from(10 + i, Money.round(9.9 - i * 0.1)));
    expect(codeOf(() => VolumeBreaks.validate(10, breaks))).toBe("too_many_breaks");
  });

  it.each([
    [1, null],
    [9, null],
    [10, 10],
    [49, 10],
    [50, 50],
    [1000, 50],
  ])("apply the break a quantity of %s reaches", (quantity, expected) => {
    expect(VolumeBreaks.for([from(10, 9), from(50, 8)], quantity)?.minQuantity ?? null).toBe(expected);
  });
});
