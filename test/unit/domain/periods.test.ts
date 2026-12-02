import { describe, expect, it } from "vitest";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { SalesPeriod } from "../../../src/domain/common/sales-period.js";
import { CommissionPeriod } from "../../../src/domain/periods/commission-period.js";
import { codeOf, February, January, March, Now, ruleError, Today } from "../support/test-data.js";

const totals = (statementCount: number, totalCommission: number, totalClawbacks: number) => ({ statementCount, totalCommission, totalClawbacks });

function created(period: SalesPeriod, id = 7): CommissionPeriod {
  const record = CommissionPeriod.create(period, Now);
  record.assignId(id);
  return record;
}

function calculated(period: SalesPeriod): CommissionPeriod {
  const record = created(period);
  record.recordRun(totals(3, 1_000, 50), Today, "user1", Now);
  record.dequeueEvents();
  return record;
}

function transitionError(action: () => unknown): InvalidStatusTransitionError {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(InvalidStatusTransitionError);
    return error as InvalidStatusTransitionError;
  }
  throw new Error("Expected a transition error.");
}

describe("a commission period", () => {
  it("starts open and not run", () => {
    const record = CommissionPeriod.create(February, Now);
    expect([record.status, record.runCount, record.needsRerun]).toEqual(["Open", 0, false]);
    expect(record.allowedTransitions).toEqual(["Calculated"]);
    expect(record.state.periodStart).toBe("2026-02-01");
  });

  it("records the totals of a run and raises PeriodCalculated", () => {
    const record = created(February);
    record.recordRun(totals(4, 2_850, 236.7), Today, "user1", Now);
    const { status, runCount, statementCount, totalCommission, totalClawbacks, lastRunBy } = record.state;
    expect([status, runCount, statementCount, totalCommission, totalClawbacks, lastRunBy]).toEqual(["Calculated", 1, 4, 2_850, 236.7, "user1"]);
    expect(record.dequeueEvents()).toEqual([
      {
        type: "PeriodCalculated",
        occurredAt: Now,
        periodId: 7,
        period: "2026-02",
        runNumber: 1,
        statementCount: 4,
        totalCommission: 2_850,
        totalClawbacks: 236.7,
        calculatedBy: "user1",
      },
    ]);
  });

  it("can be run again until it is locked", () => {
    const record = calculated(February);
    record.recordRun(totals(5, 1_200, 0), Today, "user2", new Date(Now.getTime() + 3_600_000));
    expect([record.runCount, record.state.statementCount, record.state.totalCommission, record.state.lastRunBy]).toEqual([2, 5, 1_200, "user2"]);
    expect(record.dequeueEvents().map((e) => (e as unknown as { runNumber: number }).runNumber)).toEqual([2]);
  });

  it("can be run in the current month but not a future one", () => {
    created(March).recordRun(totals(0, 0, 0), Today, "user1", Now);
    const next = CommissionPeriod.create(new SalesPeriod(2026, 4), Now);
    const error = ruleError(() => next.recordRun(totals(0, 0, 0), Today, "user1", Now));
    expect([error.code, error.message]).toEqual(["period_not_started", "Period 2026-04 has not started yet."]);
    expect(next.hasEvents).toBe(false);
  });

  it("needs another run when a calculated month changes", () => {
    const open = CommissionPeriod.create(February, Now);
    const record = calculated(January);
    open.markChanged();
    record.markChanged();
    expect(open.needsRerun).toBe(false);
    expect(record.needsRerun).toBe(true);
    record.recordRun(totals(3, 1_000, 0), Today, "user1", Now);
    expect(record.needsRerun).toBe(false);
  });

  it("takes no changes and no runs once locked", () => {
    const record = calculated(February);
    record.lock(Today, null, "user1", Now);
    expect(codeOf(() => record.markChanged())).toBe("period_locked");
    expect(transitionError(() => record.recordRun(totals(1, 1, 0), Today, "user1", Now)).message).toBe(
      "Commission period cannot move from Locked to Calculated.",
    );
  });

  it("becomes final when locked and raises PeriodLocked", () => {
    const record = calculated(February);
    record.lock(Today, null, "user2", Now);
    expect([record.status, record.state.lockedBy, record.state.lockedAt, record.isLocked]).toEqual(["Locked", "user2", Now, true]);
    expect(record.allowedTransitions).toEqual([]);
    expect(record.dequeueEvents()).toEqual([
      { type: "PeriodLocked", occurredAt: Now, periodId: 7, period: "2026-02", totalCommission: 1_000, totalClawbacks: 50, lockedBy: "user2" },
    ]);
  });

  it("cannot be locked without a run", () => {
    const error = transitionError(() => CommissionPeriod.create(February, Now).lock(Today, null, "user1", Now));
    expect([error.from, error.to]).toEqual(["Open", "Locked"]);
  });

  it("is locked only after it ends", () => {
    const record = calculated(March);
    const error = ruleError(() => record.lock(Today, null, "user1", Now));
    expect([error.code, error.message]).toEqual(["period_not_ended", "Period 2026-03 runs until 2026-03-31 and can only be locked after it ends."]);
    expect(codeOf(() => record.lock("2026-03-31", null, "user1", Now))).toBe("period_not_ended");
    record.lock("2026-04-01", null, "user1", Now);
    expect(record.status).toBe("Locked");
  });

  it("must be run again before locking after a change", () => {
    const record = calculated(February);
    record.markChanged();
    expect(codeOf(() => record.lock(Today, null, "user1", Now))).toBe("period_needs_rerun");
    expect(record.status).toBe("Calculated");
  });

  it("is locked after every earlier month with activity", () => {
    const error = ruleError(() => calculated(February).lock(Today, January, "user1", Now));
    expect([error.code, error.message]).toEqual(["earlier_period_unlocked", "Period 2026-01 has commission activity and must be locked before 2026-02."]);
  });

  it("is closed up to the last locked month", () => {
    expect(() => CommissionPeriod.ensureOpen(March, February)).not.toThrow();
    expect(() => CommissionPeriod.ensureOpen(January, null)).not.toThrow();
    const same = ruleError(() => CommissionPeriod.ensureOpen(February, February));
    const earlier = ruleError(() => CommissionPeriod.ensureOpen(January, February));
    expect(same.message).toBe("Period 2026-02 is locked; deals, refunds and plans in it can no longer change.");
    expect(earlier.message).toBe("Period 2026-01 comes before the locked period 2026-02; deals, refunds and plans in it can no longer change.");
    expect([same.code, earlier.code]).toEqual(["period_locked", "period_locked"]);
  });
});
