import { describe, expect, it } from "vitest";
import { Clawback } from "../../../src/domain/clawbacks/clawback.js";
import { ClawbackCalculator } from "../../../src/domain/clawbacks/clawback-calculator.js";
import { day, deal, January, March, Now, rep, Today } from "../support/test-data.js";

describe("clawbacks", () => {
  const ann = rep(1);
  const ben = rep(2);

  it("take back each rep's part of the refund at their effective rate", () => {
    const d = deal(2, 30_000, day(January, 10), [ann, 60], [ben, 40]);
    expect(ClawbackCalculator.calculate(d, 5_000, new Map([[1, 3.89], [2, 6]]))).toEqual([
      { repId: 1, sharePercent: 60, refundedCredit: 3_000, ratePercent: 3.89, amount: 116.7 },
      { repId: 2, sharePercent: 40, refundedCredit: 2_000, ratePercent: 6, amount: 120 },
    ]);
  });

  it("take nothing from a rep who earned nothing", () => {
    const d = deal(2, 4_000, day(January, 10), [ann, 50], [ben, 50]);
    expect(ClawbackCalculator.calculate(d, 4_000, new Map([[1, 0], [2, 5]])).map((s) => s.repId)).toEqual([2]);
  });

  it("drop parts smaller than a cent", () => {
    expect(ClawbackCalculator.calculate(deal(2, 100, day(January, 10), [ann, 100]), 0.1, new Map([[1, 3]]))).toEqual([]);
  });

  it("treat a rep without a statement in the deal's month as a programming error", () => {
    expect(() => ClawbackCalculator.calculate(deal(2, 100, day(January, 10), [ann, 100]), 50, new Map())).toThrow(Error);
  });

  it("fall in the month of the refund and raise ClawbackCreated", () => {
    const d = deal(2, 30_000, day(January, 10), [ann, 60], [ben, 40]);
    const refund = d.recordRefund({ amount: 5_000, refundDate: day(March, 6), reason: "Returned" }, true, Today, "user1", Now);
    const clawback = Clawback.create(d, refund, { repId: 1, sharePercent: 60, refundedCredit: 3_000, ratePercent: 3.89, amount: 116.7 }, Now);
    clawback.assignId(9);
    expect([clawback.period.toString(), clawback.originalPeriod.toString(), clawback.dealReference, clawback.amount]).toEqual([
      "2026-03",
      "2026-01",
      "D-2",
      116.7,
    ]);
    expect(clawback.dequeueEvents()).toEqual([
      { type: "ClawbackCreated", occurredAt: Now, clawbackId: 9, dealId: 2, repId: 1, period: "2026-03", originalPeriod: "2026-01", amount: 116.7 },
    ]);
  });

  it("cannot fall in the deal's own month", () => {
    const d = deal(2, 1_000, day(March, 2), [ann, 100]);
    const refund = d.recordRefund({ amount: 500, refundDate: day(March, 6), reason: null }, true, Today, "user1", Now);
    expect(() => Clawback.create(d, refund, { repId: 1, sharePercent: 100, refundedCredit: 500, ratePercent: 3, amount: 15 }, Now)).toThrow(Error);
  });
});
