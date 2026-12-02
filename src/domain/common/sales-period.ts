import { addMonths, isDateOnly, lastOfMonth, type DateOnly } from "./dates.js";
import { BusinessRuleError } from "./errors.js";

const pattern = /^(\d{4})-(\d{2})$/;

/** A calendar month that commission is calculated for, written yyyy-MM. */
export class SalesPeriod {
  static readonly FirstYear = 2000;
  static readonly LastYear = 2100;

  readonly year: number;
  readonly month: number;

  constructor(year: number, month: number) {
    if (!Number.isInteger(year) || !Number.isInteger(month) || year < SalesPeriod.FirstYear || year > SalesPeriod.LastYear || month < 1 || month > 12) {
      throw new BusinessRuleError("invalid_period", `A period is a month between ${SalesPeriod.FirstYear}-01 and ${SalesPeriod.LastYear}-12.`);
    }
    this.year = year;
    this.month = month;
  }

  static of(date: DateOnly): SalesPeriod {
    return new SalesPeriod(Number(date.slice(0, 4)), Number(date.slice(5, 7)));
  }

  static tryParse(text: string | null | undefined): SalesPeriod | null {
    const match = pattern.exec(text?.trim() ?? "");
    if (!match || !isDateOnly(`${match[0]}-01`)) {
      return null;
    }
    const year = Number(match[1]);
    return year < SalesPeriod.FirstYear || year > SalesPeriod.LastYear ? null : new SalesPeriod(year, Number(match[2]));
  }

  static parse(text: string): SalesPeriod {
    const period = SalesPeriod.tryParse(text);
    if (!period) {
      throw new BusinessRuleError("invalid_period", `'${text}' is not a month in the form yyyy-MM.`);
    }
    return period;
  }

  get start(): DateOnly {
    return `${this.toString()}-01`;
  }

  get end(): DateOnly {
    return lastOfMonth(this.start);
  }

  get next(): SalesPeriod {
    return SalesPeriod.of(addMonths(this.start, 1));
  }

  get previous(): SalesPeriod {
    return SalesPeriod.of(addMonths(this.start, -1));
  }

  plus(months: number): SalesPeriod {
    return SalesPeriod.of(addMonths(this.start, months));
  }

  contains(date: DateOnly): boolean {
    return date.slice(0, 7) === this.toString();
  }

  compare(other: SalesPeriod): number {
    return this.year * 12 + this.month - (other.year * 12 + other.month);
  }

  equals(other: SalesPeriod | null | undefined): boolean {
    return other !== null && other !== undefined && this.compare(other) === 0;
  }

  isBefore(other: SalesPeriod): boolean {
    return this.compare(other) < 0;
  }

  isAfter(other: SalesPeriod): boolean {
    return this.compare(other) > 0;
  }

  toString(): string {
    return `${String(this.year).padStart(4, "0")}-${String(this.month).padStart(2, "0")}`;
  }

  toJSON(): string {
    return this.toString();
  }
}
