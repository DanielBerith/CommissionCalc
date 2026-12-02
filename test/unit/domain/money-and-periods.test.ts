import { describe, expect, it } from "vitest";
import { Money } from "../../../src/domain/common/money.js";
import { SalesPeriod } from "../../../src/domain/common/sales-period.js";
import { codeOf, February, January, March, ruleError, Today } from "../support/test-data.js";

describe("money", () => {
  it.each([
    [1.005, 1.01],
    [1.004, 1],
    [-1.005, -1.01],
    [116.695, 116.7],
  ])("rounds %d to %d, half away from zero", (value, expected) => {
    expect(Money.round(value)).toBe(expected);
  });

  it.each([0.01, 5_000, 100_000_000])("accepts the positive amount %d in cents", (value) => {
    expect(Money.amount(value, "The amount")).toBe(value);
  });

  it.each([
    [0, "The amount must be more than 0 and at most 100,000,000.00."],
    [-5, "The amount must be more than 0 and at most 100,000,000.00."],
    [100_000_000.01, "The amount must be more than 0 and at most 100,000,000.00."],
    [10.001, "The amount can have at most 2 decimals."],
    [Number.NaN, "The amount must be more than 0 and at most 100,000,000.00."],
  ])("refuses the amount %d", (value, message) => {
    const error = ruleError(() => Money.amount(value, "The amount"));
    expect([error.code, error.message]).toEqual(["invalid_amount", message]);
  });

  it.each([
    [0, true, true],
    [0, false, false],
    [0.01, false, true],
    [100, false, true],
    [100.01, true, false],
    [-1, true, false],
    [12.345, true, false],
  ])("checks %d as a percentage (zero allowed: %s)", (value, allowZero, valid) => {
    if (valid) {
      expect(Money.percentage(value, "Rate", allowZero)).toBe(value);
    } else {
      expect(codeOf(() => Money.percentage(value, "Rate", allowZero))).toBe("invalid_percentage");
    }
  });

  it("formats amounts and percentages the same everywhere", () => {
    expect(Money.format(1_234_567.5)).toBe("1,234,567.50");
    expect(Money.format(0)).toBe("0.00");
    expect(Money.format(-116.7)).toBe("-116.70");
    expect(Money.percent(5.5)).toBe("5.5%");
    expect(Money.percent(3)).toBe("3%");
    expect(Money.percent(3.89)).toBe("3.89%");
  });
});

describe("a sales period", () => {
  it("runs from the first to the last day of its month", () => {
    expect([February.start, February.end]).toEqual(["2026-02-01", "2026-02-28"]);
    expect(new SalesPeriod(2028, 2).end).toBe("2028-02-29");
    expect(new SalesPeriod(2026, 12).end).toBe("2026-12-31");
  });

  it("moves to the next and previous month across year ends", () => {
    expect(new SalesPeriod(2026, 12).next.toString()).toBe("2027-01");
    expect(January.previous.toString()).toBe("2025-12");
    expect(March.plus(-3).toString()).toBe("2025-12");
  });

  it.each([
    [1999, 12],
    [2101, 1],
    [2026, 0],
    [2026, 13],
    [2026, 1.5],
  ])("refuses %d-%d", (year, month) => {
    expect(codeOf(() => new SalesPeriod(year, month))).toBe("invalid_period");
  });

  it.each([
    ["2026-03", 2026, 3],
    [" 2026-11 ", 2026, 11],
    ["2000-01", 2000, 1],
    ["2100-12", 2100, 12],
  ])("reads %j as a month", (text, year, month) => {
    expect(SalesPeriod.tryParse(text)?.equals(new SalesPeriod(year, month))).toBe(true);
  });

  it.each([null, "", "2026-3", "2026-13", "2026/03", "2026-03-01", "1999-12", "2101-01", "March"])("does not read %j as a month", (text) => {
    expect(SalesPeriod.tryParse(text)).toBeNull();
    if (text !== null) {
      expect(codeOf(() => SalesPeriod.parse(text))).toBe("invalid_period");
    }
  });

  it("compares in calendar order", () => {
    expect(new SalesPeriod(2025, 12).isBefore(January)).toBe(true);
    expect(March.isAfter(February)).toBe(true);
    expect(March.equals(new SalesPeriod(2026, 3))).toBe(true);
    expect([March, January, February].sort((a, b) => a.compare(b)).map(String)).toEqual(["2026-01", "2026-02", "2026-03"]);
  });

  it("contains the dates of its month only", () => {
    expect(March.contains("2026-03-01")).toBe(true);
    expect(March.contains("2026-03-31")).toBe(true);
    expect(March.contains("2026-04-01")).toBe(false);
    expect(March.contains("2025-03-15")).toBe(false);
    expect(SalesPeriod.of(Today).equals(March)).toBe(true);
  });

  it("is written as yyyy-MM, also in JSON", () => {
    expect(March.toString()).toBe("2026-03");
    expect(JSON.stringify({ period: March })).toBe('{"period":"2026-03"}');
  });
});
