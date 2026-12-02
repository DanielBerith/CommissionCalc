import { describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError, NotFoundError } from "../../../src/domain/common/errors.js";
import { Deal } from "../../../src/domain/deals/deal.js";
import { DealSplits, type SplitShare } from "../../../src/domain/deals/deal-splits.js";
import { codeOf, day, deal, details, February, January, March, Now, rep, reps, ruleError, Today } from "../support/test-data.js";

function shares(...list: [repId: number, sharePercent: number][]): SplitShare[] {
  return list.map(([repId, sharePercent]) => ({ repId, sharePercent }));
}

describe("deal splits", () => {
  const team = reps(rep(1), rep(2), rep(3));

  it("accept shares adding up to 100", () => {
    expect(DealSplits.validate(shares([1, 50], [2, 30.5], [3, 19.5]), team)).toHaveLength(3);
  });

  it("must add up to exactly 100", () => {
    const error = ruleError(() => DealSplits.validate(shares([1, 60], [2, 30]), team));
    expect([error.code, error.message]).toEqual(["split_not_100", "The shares add up to 90%; they must add up to 100%."]);
    expect(codeOf(() => DealSplits.validate(shares([1, 60], [2, 40.01]), team))).toBe("split_not_100");
  });

  it("name between one and five reps", () => {
    const six = [1, 2, 3, 4, 5, 6].map((i) => rep(i));
    expect(codeOf(() => DealSplits.validate([], team))).toBe("invalid_split");
    expect(codeOf(() => DealSplits.validate(six.map((r) => ({ repId: r.id, sharePercent: 100 / 6 })), reps(...six)))).toBe("invalid_split");
  });

  it("name each rep once", () => {
    const error = ruleError(() => DealSplits.validate(shares([1, 50], [1, 50]), team));
    expect([error.code, error.message]).toEqual(["duplicate_split_rep", "Rep R-001 is named more than once in the split."]);
  });

  it("report an unknown rep as not found", () => {
    expect(() => DealSplits.validate(shares([9, 100]), team)).toThrow(NotFoundError);
  });

  it.each([0, -10, 100.5, 33.333])("refuse the share %d", (share) => {
    expect(codeOf(() => DealSplits.validate(shares([1, share], [2, 100 - share]), team))).toBe("invalid_percentage");
  });

  it("only keep inactive reps who were already on the deal", () => {
    const left = rep(4);
    left.deactivate();
    expect(codeOf(() => DealSplits.validate(shares([4, 100]), reps(left)))).toBe("rep_inactive");
    expect(DealSplits.validate(shares([4, 100]), reps(left), new Set([4]))).toHaveLength(1);
  });

  it("give the last share what rounding leaves", () => {
    expect(DealSplits.divide(100, [33.33, 33.33, 33.34])).toEqual([33.33, 33.33, 33.34]);
    expect(DealSplits.divide(10, [33.33, 33.33, 33.34])).toEqual([3.33, 3.33, 3.34]);
    expect(DealSplits.divide(0.01, [50, 50]).reduce((a, b) => a + b, 0)).toBe(0.01);
  });

  it.each([
    [30_000, 60, 18_000, 12_000],
    [10_000.01, 50, 5_000.01, 5_000],
    [0, 70, 0, 0],
  ])("divide %d at %d%% into parts that add up", (amount, first, firstPart, secondPart) => {
    expect(DealSplits.divide(amount, [first, 100 - first])).toEqual([firstPart, secondPart]);
  });
});

describe("a deal", () => {
  const ann = rep(1);
  const ben = rep(2);

  it("is booked in the month it closed", () => {
    const d = deal(1, 30_000, day(February, 10), [ann, 60], [ben, 40]);
    expect([d.status, d.period.toString(), d.commissionableAmount]).toEqual(["Booked", "2026-02", 30_000]);
    expect(d.credits()).toEqual([
      { repId: 1, sharePercent: 60, credited: 18_000 },
      { repId: 2, sharePercent: 40, credited: 12_000 },
    ]);
    expect(d.allowedTransitions).toEqual(["Voided"]);
  });

  it("cannot close in the future", () => {
    expect(codeOf(() => deal(1, 1_000, addDays(Today, 1), [ann, 100]))).toBe("close_date_in_future");
    expect(deal(2, 1_000, Today, [ann, 100]).closeDate).toBe(Today);
  });

  it("checks its amount", () => {
    expect(codeOf(() => deal(1, 0, Today, [ann, 100]))).toBe("invalid_amount");
  });

  it("can be changed and moved while booked", () => {
    const d = deal(1, 30_000, day(February, 10), [ann, 100]);
    d.change({ description: "Renamed", amount: 32_000, closeDate: day(March, 2), splits: shares([2, 100]) }, reps(ben), Today);
    expect([d.description, d.amount, d.period.toString()]).toEqual(["Renamed", 32_000, "2026-03"]);
    expect(d.splits.map((s) => s.repId)).toEqual([2]);
  });

  it("keeps a rep who left when it is changed", () => {
    const left = rep(3);
    const d = deal(1, 10_000, day(March, 2), [left, 50], [ann, 50]);
    left.deactivate();
    d.change(details(12_000, day(March, 2), [left, 50], [ann, 50]), reps(left, ann), Today);
    expect(d.amount).toBe(12_000);
  });

  it("cannot change or be refunded once voided", () => {
    const d = deal(1, 30_000, day(March, 2), [ann, 100]);
    d.void("user1", " Entered twice ", Now);
    expect([d.status, d.voidedBy, d.voidReason, d.voidedAt]).toEqual(["Voided", "user1", "Entered twice", Now]);
    expect(codeOf(() => d.change(details(1_000, Today, [ann, 100]), reps(ann), Today))).toBe("deal_voided");
    expect(codeOf(() => d.recordRefund({ amount: 10, refundDate: Today, reason: null }, false, Today, "user1", Now))).toBe("deal_voided");
    expect(() => d.void("user1", null, Now)).toThrow(InvalidStatusTransitionError);
  });

  it("lowers the commissionable amount for a refund before the lock", () => {
    const d = deal(1, 16_000, day(February, 8), [ann, 50], [ben, 50]);
    const refund = d.recordRefund({ amount: 4_000, refundDate: day(February, 20), reason: "Seats returned" }, false, Today, "user1", Now);
    expect(refund.createsClawback).toBe(false);
    expect([d.refundedAmount, d.remainingAmount, d.commissionableAmount]).toEqual([4_000, 12_000, 12_000]);
    expect(d.credits().map((c) => c.credited)).toEqual([6_000, 6_000]);
  });

  it("keeps the commissionable amount for a refund after the lock", () => {
    const d = deal(1, 30_000, day(January, 10), [ann, 100]);
    const refund = d.recordRefund({ amount: 5_000, refundDate: day(February, 6), reason: null }, true, Today, "user1", Now);
    expect(refund.createsClawback).toBe(true);
    expect([d.refundedAmount, d.remainingAmount, d.commissionableAmount]).toEqual([5_000, 25_000, 30_000]);
  });

  it("cannot be refunded more than is left", () => {
    const d = deal(1, 10_000, day(March, 2), [ann, 100]);
    d.recordRefund({ amount: 6_000, refundDate: Today, reason: null }, false, Today, "user1", Now);
    const error = ruleError(() => d.recordRefund({ amount: 4_000.01, refundDate: Today, reason: null }, false, Today, "user1", Now));
    expect([error.code, error.message]).toEqual(["refund_exceeds_deal", "Only 4,000.00 of deal D-1 is left to refund."]);
    d.recordRefund({ amount: 4_000, refundDate: Today, reason: null }, false, Today, "user1", Now);
    expect(d.remainingAmount).toBe(0);
  });

  it("dates a refund between the close date and today", () => {
    const d = deal(1, 10_000, day(March, 5), [ann, 100]);
    const refund = (amount: number, refundDate: string) => () => d.recordRefund({ amount, refundDate, reason: null }, false, Today, "user1", Now);
    expect(codeOf(refund(10, day(March, 4)))).toBe("refund_before_close");
    expect(codeOf(refund(10, addDays(Today, 1)))).toBe("refund_in_future");
    expect(codeOf(refund(0, Today))).toBe("invalid_amount");
  });

  it("can no longer change or be voided once refunded", () => {
    const d = deal(1, 10_000, day(March, 5), [ann, 100]);
    d.recordRefund({ amount: 100, refundDate: Today, reason: null }, false, Today, "user1", Now);
    expect(codeOf(() => d.change(details(9_000, Today, [ann, 100]), reps(ann), Today))).toBe("deal_has_refunds");
    expect(codeOf(() => d.void("user1", null, Now))).toBe("deal_has_refunds");
  });

  it("has a code as its reference", () => {
    expect(Deal.create(" d-77 ", details(1, Today, [ann, 100]), reps(ann), Today, Now).reference).toBe("D-77");
    expect(codeOf(() => Deal.create("D 77", details(1, Today, [ann, 100]), reps(ann), Today, Now))).toBe("invalid_code");
  });
});
