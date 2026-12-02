import { Money } from "../../domain/common/money.js";
import { number } from "./validation.js";

/** A price from a request: more than 0, at most the maximum price, in whole cents. */
export function price() {
  return number({ min: 0, max: Money.MaxPrice, decimals: Money.Decimals });
}
