import { Money } from "../../domain/common/money.js";
import { number } from "./validation.js";

export function amount() {
  return number({ min: 0, max: Money.MaxAmount, decimals: Money.Decimals });
}

export function percentage(allowZero: boolean) {
  return number({ min: 0, minInclusive: allowZero, max: 100, decimals: Money.Decimals });
}
