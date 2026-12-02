import { BusinessRuleError } from "./errors.js";
import { Formats } from "./formats.js";
import { hasAtMostDecimals, round } from "./numbers.js";

/** Amounts in the one currency the engine works in, kept to cents. */
export const Money = {
  MaxAmount: 100_000_000,
  Decimals: 2,

  round(amount: number): number {
    return round(amount, Money.Decimals);
  },

  amount(value: number, field: string): number {
    if (!Number.isFinite(value) || value <= 0 || value > Money.MaxAmount) {
      throw new BusinessRuleError("invalid_amount", `${field} must be more than 0 and at most ${Money.format(Money.MaxAmount)}.`);
    }
    if (!hasAtMostDecimals(value, Money.Decimals)) {
      throw new BusinessRuleError("invalid_amount", `${field} can have at most ${Money.Decimals} decimals.`);
    }
    return value;
  },

  percentage(value: number, field: string, allowZero: boolean): number {
    if (!Number.isFinite(value) || (allowZero ? value < 0 : value <= 0) || value > 100 || !hasAtMostDecimals(value, Money.Decimals)) {
      const lowest = allowZero ? "at least 0" : "more than 0";
      throw new BusinessRuleError("invalid_percentage", `${field} must be ${lowest} and at most 100, with at most 2 decimals.`);
    }
    return value;
  },

  format(amount: number): string {
    return Formats.amount(amount);
  },

  /** 3%, 5.5% or 3.89% */
  percent(value: number): string {
    return `${Formats.number(value)}%`;
  },
};
