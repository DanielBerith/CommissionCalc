import { describe, expect, it } from "vitest";
import { CommissionCalculator, type PeriodCalculation, RepCalculation } from "../../../src/domain/calculation/commission-calculator.js";
import { Clawback } from "../../../src/domain/clawbacks/clawback.js";
import { ClawbackCalculator } from "../../../src/domain/clawbacks/clawback-calculator.js";
import type { SalesPeriod } from "../../../src/domain/common/sales-period.js";
import type { Deal } from "../../../src/domain/deals/deal.js";
import { TierResult } from "../../../src/domain/plans/tier-calculator.js";
import type { SalesRep } from "../../../src/domain/reps/sales-rep.js";
import { CommissionStatement } from "../../../src/domain/statements/commission-statement.js";
import { day, deal, February, January, March, Now, rep, ruleError, senior, standard, Today } from "../support/test-data.js";

const std = standard(1);
const sen = senior(2);
const plans = new Map([
  [1, std],
  [2, sen],
]);

function run(period: SalesPeriod, reps: SalesRep[], deals: Deal[], ...clawbacks: Clawback[]): PeriodCalculation {
  return CommissionCalculator.calculate(period, reps, plans, deals, clawbacks);
}

function clawbackFor(r: SalesRep, d: Deal, refund: number, rate: number, id: number): Clawback {
  const recorded = d.recordRefund({ amount: refund, refundDate: day(February, 6), reason: null }, true, Today, "user1", Now);
  const share = ClawbackCalculator.calculate(d, refund, new Map(d.splits.map((s) => [s.repId, rate]))).find((s) => s.repId === r.id);
  if (!share) {
    throw new Error("No share for the rep.");
  }
  const clawback = Clawback.create(d, recorded, share, Now);
  clawback.assignId(id);
  return clawback;
}

function only<T>(items: readonly T[]): T {
  expect(items).toHaveLength(1);
  return items[0] as T;
}

describe("the commission calculator", () => {
  it("pays each rep on the sum of their shares", () => {
    const [ann, ben] = [rep(1, std), rep(2, sen)];
    const deals = [
      deal(1, 18_000, day(January, 3), [ann, 100]),
      deal(2, 30_000, day(January, 10), [ann, 60], [ben, 40]),
      deal(3, 45_000, day(January, 15), [ben, 100]),
    ];
    const result = run(January, [ann, ben], deals);
    expect(result.reps.map((r) => [r.rep.code, r.sales, r.commission])).toEqual([
      ["R-001", 36_000, 1_400],
      ["R-002", 57_000, 3_420],
    ]);
    expect([result.totalCommission, result.totalClawbacks]).toEqual([4_820, 0]);
    expect(result.reps[0]?.deals.map((d) => d.reference)).toEqual(["D-1", "D-2"]);
    expect(result.reps[0]?.deals[1]?.credited).toBe(18_000);
  });

  it("counts only booked deals closed in the month", () => {
    const ann = rep(1, std);
    const voided = deal(1, 5_000, day(January, 3), [ann, 100]);
    voided.void("user1", null, Now);
    const deals = [voided, deal(2, 7_000, day(February, 1), [ann, 100]), deal(3, 1_000, day(January, 31), [ann, 100])];
    const r = only(run(January, [ann], deals).reps);
    expect([r.sales, r.commission]).toEqual([1_000, 30]);
    expect(r.deals.map((d) => d.reference)).toEqual(["D-3"]);
  });

  it("credits less sales for a refund before the lock", () => {
    const [ann, ben] = [rep(1, std), rep(2, std)];
    const d = deal(1, 16_000, day(January, 8), [ann, 50], [ben, 50]);
    d.recordRefund({ amount: 4_000, refundDate: day(January, 20), reason: null }, false, Today, "user1", Now);
    const result = run(January, [ann, ben], [d]);
    expect(result.reps.map((r) => r.sales)).toEqual([6_000, 6_000]);
    expect([result.reps[0]?.deals[0]?.dealAmount, result.reps[0]?.deals[0]?.commissionableAmount]).toEqual([16_000, 12_000]);
  });

  it("uses the plan in force in the month", () => {
    const r = rep(1, std, January);
    r.assignPlan(sen, February, null, "user1", Now);
    const deals = [deal(1, 40_000, day(January, 5), [r, 100]), deal(2, 40_000, day(February, 5), [r, 100])];
    const january = only(run(January, [r], deals).reps);
    const february = only(run(February, [r], deals).reps);
    expect([january.plan?.code, january.commission]).toEqual(["STD", 1_600]);
    expect([february.plan?.code, february.commission]).toEqual(["SENIOR", 2_400]);
  });

  it("gives active reps with a plan a statement even without deals", () => {
    const [idle, noPlan, left] = [rep(1, std), rep(2), rep(3, std)];
    left.deactivate();
    const r = only(run(January, [idle, noPlan, left], []).reps);
    expect([r.rep, r.sales, r.commission]).toEqual([idle, 0, 0]);
  });

  it("gives a rep who left a statement for their deals and clawbacks", () => {
    const left = rep(1, std);
    const clawback = clawbackFor(left, deal(2, 7_500, day(January, 18), [left, 100]), 7_500, 3, 1);
    left.deactivate();
    const r = only(run(February, [left], [], clawback).reps);
    expect([r.sales, r.commission, r.clawbackTotal, r.netPayable]).toEqual([0, 0, 225, -225]);
    expect(r.clawbacks).toEqual([
      { clawbackId: 1, dealId: 2, dealReference: "D-2", originalPeriod: "2026-01", refundedCredit: 7_500, ratePercent: 3, amount: 225 },
    ]);
  });

  it("deducts clawbacks only in their own month", () => {
    const ann = rep(1, std);
    const clawback = clawbackFor(ann, deal(2, 30_000, day(January, 10), [ann, 100]), 5_000, 3.89, 1);
    const february = only(run(February, [ann], [deal(3, 24_000, day(February, 4), [ann, 100])], clawback).reps);
    const march = only(run(March, [ann], [], clawback).reps);
    expect([february.commission, february.clawbackTotal, february.netPayable]).toEqual([800, 194.5, 605.5]);
    expect(march.clawbackTotal).toBe(0);
  });

  it("stops the run for reps with deals but no plan", () => {
    const [ann, ben, cat] = [rep(1), rep(2, std), rep(3)];
    const deals = [deal(1, 1_000, day(January, 3), [ann, 50], [ben, 50]), deal(2, 2_000, day(January, 4), [cat, 100])];
    const error = ruleError(() => run(January, [ann, ben, cat], deals));
    expect([error.code, error.message]).toEqual(["rep_without_plan", "R-001, R-003 have deals in 2026-01 but no commission plan for it; assign a plan first."]);
    expect(ruleError(() => run(January, [ann, ben], deals.slice(0, 1))).message).toBe(
      "R-001 has deals in 2026-01 but no commission plan for it; assign a plan first.",
    );
  });

  it("treats a plan the caller did not load as a programming error", () => {
    expect(() => CommissionCalculator.calculate(January, [rep(1, standard(5))], plans, [], [])).toThrow("Plan 5 was not loaded.");
  });

  it("orders statements by rep code", () => {
    expect(run(January, [rep(3, std), rep(1, std), rep(2, sen)], []).reps.map((r) => r.rep.code)).toEqual(["R-001", "R-002", "R-003"]);
  });

  it("explains the figures in a summary", () => {
    const ann = rep(1, std);
    const clawback = clawbackFor(ann, deal(2, 30_000, day(January, 10), [ann, 100]), 5_000, 3.89, 1);
    const deals = [deal(3, 24_000, day(February, 4), [ann, 100]), deal(4, 12_000, day(February, 9), [ann, 100])];
    expect(run(February, [ann], deals, clawback).reps[0]?.summary).toBe(
      "Sales 36,000.00 from 2 deals; plan STD (Marginal): 3% on 20,000.00 + 5% on 16,000.00 = 1,400.00; less clawbacks of 194.50 for D-2; net 1,205.50.",
    );
  });

  it("explains months without sales or without a plan", () => {
    const [idle, left] = [rep(1, std), rep(2)];
    const clawback = clawbackFor(left, deal(3, 1_000, day(January, 10), [left, 100]), 1_000, 3, 1);
    const reps = run(February, [idle, left], [], clawback).reps;
    expect(reps[0]?.summary).toBe("Sales 0.00 from 0 deals; plan STD (Marginal): no commission; net 0.00.");
    expect(reps[1]?.summary).toBe("Sales 0.00 from 0 deals; no commission plan this month; less clawbacks of 30.00 for D-3; net -30.00.");
    expect(run(January, [idle], [deal(4, 5_000, day(January, 2), [idle, 100])]).reps[0]?.summary).toBe(
      "Sales 5,000.00 from 1 deal; plan STD (Marginal): 3% on 5,000.00 = 150.00; net 150.00.",
    );
  });
});

describe("a commission statement", () => {
  function calculate(r: SalesRep, ...amounts: number[]): RepCalculation {
    return only(
      CommissionCalculator.calculate(
        January,
        [r],
        new Map([[1, std]]),
        amounts.map((a, i) => deal(i + 1, a, day(January, i + 1), [r, 100])),
        [],
      ).reps,
    );
  }

  it("copies the figures of its calculation", () => {
    const r = rep(1, std);
    const s = CommissionStatement.create(calculate(r, 18_000, 18_000), January, 1, Now).state;
    expect([s.periodStart, s.repId, s.repCode, s.repName, s.planId, s.planCode, s.method]).toEqual([
      "2026-01-01",
      1,
      "R-001",
      "Sales Rep 001",
      1,
      "STD",
      "Marginal",
    ]);
    expect([s.sales, s.commission, s.effectiveRate, s.clawbackTotal, s.netPayable]).toEqual([36_000, 1_400, 3.89, 0, 1_400]);
    expect([s.deals.length, s.tiers.length, s.clawbacks.length]).toEqual([2, 3, 0]);
    expect([s.status, s.runNumber, s.calculatedAt]).toEqual(["Draft", 1, Now]);
    expect(s.summary.startsWith("Sales 36,000.00 from 2 deals")).toBe(true);
  });

  it("takes the figures of the next run while a draft", () => {
    const r = rep(1, std);
    const statement = CommissionStatement.create(calculate(r, 18_000), January, 1, Now);
    const later = new Date(Now.getTime() + 2 * 3_600_000);
    statement.recalculate(calculate(r, 18_000, 6_500), 2, later);
    const s = statement.state;
    expect([s.sales, s.commission, s.runNumber, s.calculatedAt]).toEqual([24_500, 825, 2, later]);
  });

  it("only takes its own rep's figures", () => {
    const statement = CommissionStatement.create(calculate(rep(1, std), 1_000), January, 1, Now);
    expect(() => statement.recalculate(calculate(rep(2, std), 1_000), 2, Now)).toThrow("The calculation is for another rep.");
  });

  it("cannot change once final", () => {
    const r = rep(1, std);
    const statement = CommissionStatement.create(calculate(r, 1_000), January, 1, Now);
    const later = new Date(Now.getTime() + 3 * 86_400_000);
    statement.finalize(later);
    expect([statement.status, statement.state.finalizedAt]).toEqual(["Final", later]);
    const error = ruleError(() => statement.recalculate(calculate(r, 2_000), 2, Now));
    expect([error.code, error.message]).toEqual(["statement_final", "The 2026-01 statement of R-001 is final."]);
    expect(() => statement.finalize(Now)).toThrow("Commission statement cannot move from Final to Final.");
  });

  it("has no plan or tiers for a rep without a plan", () => {
    const calculation = new RepCalculation(rep(1), null, [], new TierResult(0, 0, []), []);
    const s = CommissionStatement.create(calculation, January, 1, Now).state;
    expect([s.planId, s.planCode, s.method, s.tiers.length]).toEqual([null, null, null, 0]);
  });

  it("shortens a summary longer than its limit", () => {
    const r = rep(1, std);
    const calculation = calculate(r, 1_000);
    Object.defineProperty(calculation, "summary", { value: "x".repeat(1_200) });
    const summary = CommissionStatement.create(calculation, January, 1, Now).state.summary;
    expect([summary.length, summary.endsWith("...")]).toEqual([CommissionStatement.SummaryMaxLength, true]);
  });
});
