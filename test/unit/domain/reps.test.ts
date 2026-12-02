import { describe, expect, it } from "vitest";
import { SalesPeriod } from "../../../src/domain/common/sales-period.js";
import { SalesRep } from "../../../src/domain/reps/sales-rep.js";
import { codeOf, draftPlan, February, January, March, Now, rep, ruleError, senior, standard } from "../support/test-data.js";

describe("a sales rep", () => {
  it("starts active without a plan", () => {
    const created = SalesRep.create(" r-001 ", " Sales Rep 001 ", Now);
    expect([created.code, created.name, created.isActive]).toEqual(["R-001", "Sales Rep 001", true]);
    expect(created.planFor(March)).toBeNull();
  });

  it("is on a plan from its month onwards", () => {
    const r = rep(1, standard(), February);
    expect(r.planFor(January)).toBeNull();
    expect(r.planFor(February)).toBe(1);
    expect(r.planFor(new SalesPeriod(2027, 6))).toBe(1);
  });

  it("moves to a later plan from that plan's month", () => {
    const r = rep(1, standard(1), January);
    r.assignPlan(senior(2), March, null, "user2", Now);
    expect([January, February, March].map((m) => r.planFor(m))).toEqual([1, 1, 2]);
    expect(r.assignments.map((a) => a.effectiveFrom.toString())).toEqual(["2026-01", "2026-03"]);
    expect(r.assignments[1]?.assignedBy).toBe("user2");
  });

  it("keeps an assignment for an earlier month in order", () => {
    const r = rep(1, senior(2), March);
    r.assignPlan(standard(1), January, null, "user1", Now);
    expect(r.assignments.map((a) => a.effectiveFrom.toString())).toEqual(["2026-01", "2026-03"]);
    expect(r.planFor(February)).toBe(1);
  });

  it("replaces the assignment for a month assigned again", () => {
    const r = rep(1, standard(1), March);
    r.assignPlan(senior(2), March, null, "user1", Now);
    expect(r.assignments.map((a) => a.planId)).toEqual([2]);
  });

  it("refuses the plan it is already on", () => {
    const r = rep(1, standard(1), January);
    const error = ruleError(() => r.assignPlan(standard(1), March, null, "user1", Now));
    expect([error.code, error.message]).toEqual(["plan_already_assigned", "R-001 is already on plan STD in 2026-03."]);
  });

  it("can only be put on an active plan", () => {
    const r = rep(1);
    const retired = senior();
    retired.retire(Now);
    expect(codeOf(() => r.assignPlan(draftPlan(3, "NEXT", "Marginal", [0, 3]), March, null, "user1", Now))).toBe("plan_not_active");
    expect(codeOf(() => r.assignPlan(retired, March, null, "user1", Now))).toBe("plan_not_active");
  });

  it("cannot change plan in a locked month", () => {
    const r = rep(1);
    const error = ruleError(() => r.assignPlan(standard(), February, February, "user1", Now));
    expect(error.code).toBe("assignment_in_locked_period");
    expect(error.message).toBe("Period 2026-02 is locked; a new plan can take effect from 2026-03 at the earliest.");
    r.assignPlan(standard(), March, February, "user1", Now);
    expect(r.planFor(March)).toBe(1);
  });

  it("is deactivated and activated once each", () => {
    const r = rep(1);
    r.deactivate();
    expect(codeOf(() => r.deactivate())).toBe("rep_already_inactive");
    r.activate();
    expect(r.isActive).toBe(true);
    expect(codeOf(() => r.activate())).toBe("rep_already_active");
  });

  it("is renamed with a trimmed, checked name", () => {
    const r = rep(1);
    r.rename("  Sales Rep 101 ");
    expect(r.name).toBe("Sales Rep 101");
    expect(codeOf(() => r.rename(" "))).toBe("required");
    expect(codeOf(() => r.rename("x".repeat(SalesRep.NameMaxLength + 1)))).toBe("too_long");
  });
});
