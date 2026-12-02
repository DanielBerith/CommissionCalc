import { describe, expect, it } from "vitest";
import { AuditService } from "../../../src/application/audit/audit-service.js";
import { ClawbackService } from "../../../src/application/clawbacks/clawback-service.js";
import { RequestValidationError, type FieldErrors } from "../../../src/application/common/errors.js";
import { MonthMessage, parseMonth } from "../../../src/application/common/validation.js";
import { DealService } from "../../../src/application/deals/deal-service.js";
import { PeriodService } from "../../../src/application/periods/period-service.js";
import { PlanService } from "../../../src/application/plans/plan-service.js";
import type { AppUnitOfWork, Repositories } from "../../../src/application/repositories.js";
import { RepService } from "../../../src/application/reps/rep-service.js";
import { StatementService } from "../../../src/application/statements/statement-service.js";
import { addDays } from "../../../src/domain/common/dates.js";
import { Today } from "../support/test-data.js";

/** Requests are checked before the unit of work is touched, so reaching it means the request passed. */
class Passed extends Error {}

const uow: AppUnitOfWork = {
  write: () => Promise.reject(new Passed()),
  read: () => {
    throw new Passed();
  },
};

const plans = new PlanService(uow);
const reps = new RepService(uow);
const deals = new DealService(uow);
const periods = new PeriodService(uow);
const statements = new StatementService(uow);
const clawbacks = new ClawbackService(uow);
const audit = new AuditService<Repositories>(uow);

async function errorsOf(action: () => unknown): Promise<FieldErrors> {
  try {
    await action();
  } catch (error) {
    if (error instanceof RequestValidationError) {
      return error.errors;
    }
    if (error instanceof Passed) {
      return {};
    }
    throw error;
  }
  return {};
}

const goodTiers = [
  { from: 0, ratePercent: 3 },
  { from: 20_000, ratePercent: 5 },
];
const goodSplits = [
  { repId: 1, sharePercent: 60 },
  { repId: 2, sharePercent: 40 },
];

describe("plan requests", () => {
  it("pass when complete", async () => {
    expect(await errorsOf(() => plans.create("user1", { code: "STD", name: "Standard", method: "Marginal", tiers: goodTiers }))).toEqual({});
  });

  it("name each missing or wrong field", async () => {
    const tiers = [{ ratePercent: 3 }, { from: -1, ratePercent: 101 }, { from: 10, ratePercent: 2.555 }];
    expect(await errorsOf(() => plans.create("user1", { code: "STD 1", name: " ", method: "Linear", tiers }))).toEqual({
      code: ["Can only contain letters, digits and dashes."],
      name: ["Required."],
      method: ["Must be one of: Marginal, Retroactive."],
      "tiers[0].from": ["Required."],
      "tiers[1].from": ["Must be at least 0."],
      "tiers[1].ratePercent": ["Must be at most 100."],
      "tiers[2].ratePercent": ["Can have at most 2 decimals."],
    });
  });

  it("need between one and ten tiers and a method", async () => {
    const update = (body: Record<string, unknown>) => errorsOf(() => plans.update("user1", 1, { name: "X", method: "Marginal", ...body }));
    expect(await update({ tiers: null })).toEqual({ tiers: ["Required."] });
    expect(await update({ tiers: [] })).toEqual({ tiers: ["Required."] });
    const eleven = Array.from({ length: 11 }, (_, i) => ({ from: i * 1000, ratePercent: i }));
    expect(await update({ tiers: eleven })).toEqual({ tiers: ["Can have at most 10 items."] });
    expect(await update({ method: null, tiers: goodTiers })).toEqual({ method: ["Required."] });
  });

  it("need sales of zero or more to calculate", async () => {
    expect(await errorsOf(() => plans.calculate(1, {}))).toEqual({ sales: ["Required."] });
    expect(await errorsOf(() => plans.calculate(1, { sales: "-1" }))).toEqual({ sales: ["Must be at least 0."] });
    expect(await errorsOf(() => plans.calculate(1, { sales: "lots" }))).toEqual({ sales: ["Must be a number."] });
    expect(await errorsOf(() => plans.calculate(1, { sales: "0" }))).toEqual({});
  });

  it("need a new code to copy but may keep the name", async () => {
    expect(await errorsOf(() => plans.copy("user1", 1, { code: "STD-2" }))).toEqual({});
    expect(await errorsOf(() => plans.copy("user1", 1, { name: "X" }))).toEqual({ code: ["Required."] });
  });

  it("check the plan list filters", async () => {
    expect(Object.keys(await errorsOf(() => plans.list({ search: "x".repeat(101), status: "Paused", method: "Linear", page: "0" })))).toEqual([
      "search",
      "status",
      "method",
      "page",
    ]);
  });
});

describe("rep requests", () => {
  it("check code, name, plan and month", async () => {
    expect(await errorsOf(() => reps.create("user1", { code: "R-001", name: "Sales Rep 001" }))).toEqual({});
    expect(await errorsOf(() => reps.rename("user1", 1, { name: "x".repeat(101) }))).toEqual({ name: ["Must be at most 100 characters."] });
    expect(await errorsOf(() => reps.assignPlan("user1", 1, { planId: 0, effectiveFrom: "2026-3" }))).toEqual({
      planId: ["Must be a positive number."],
      effectiveFrom: [MonthMessage],
    });
    expect(await errorsOf(() => reps.assignPlan("user1", 1, { planId: 1 }))).toEqual({ effectiveFrom: ["Required."] });
    expect(await errorsOf(() => reps.assignPlan("user1", 1, { planId: 1, effectiveFrom: " " }))).toEqual({ effectiveFrom: ["Required."] });
  });

  it("cannot ask for a plan and for no plan at once", async () => {
    expect(await errorsOf(() => reps.list({ planId: "1", hasPlan: "false" }))).toEqual({ hasPlan: ["Cannot be false together with planId."] });
    expect(await errorsOf(() => reps.list({ planId: "1", hasPlan: "true" }))).toEqual({});
  });
});

describe("deal requests", () => {
  const deal = (body: Record<string, unknown>) => ({ reference: "D-1", description: "Deal", amount: 1_000, closeDate: Today, splits: goodSplits, ...body });

  it("pass when complete", async () => {
    expect(await errorsOf(() => deals.create("user1", deal({})))).toEqual({});
  });

  it("name each missing or wrong field", async () => {
    const splits = [{ sharePercent: 0 }, null, { repId: -2, sharePercent: 100.5 }];
    expect(
      await errorsOf(() => deals.create("user1", { reference: null, description: null, amount: 0.001, closeDate: "1999-01-01", splits })),
    ).toEqual({
      reference: ["Required."],
      description: ["Required."],
      amount: ["Can have at most 2 decimals."],
      closeDate: ["Must be between 2000-01-01 and 2100-12-31."],
      "splits[0].repId": ["Required."],
      "splits[0].sharePercent": ["Must be greater than 0."],
      "splits[1]": ["Required."],
      "splits[2].repId": ["Must be a positive number."],
      "splits[2].sharePercent": ["Must be at most 100."],
    });
  });

  it("split a deal between one and five reps", async () => {
    const update = (splits: unknown) => errorsOf(() => deals.update("user1", 1, { description: "D", amount: 1, closeDate: Today, splits }));
    expect(await update([])).toEqual({ splits: ["Required."] });
    expect(await update(Array.from({ length: 6 }, (_, i) => ({ repId: i + 1, sharePercent: 10 })))).toEqual({ splits: ["Can have at most 5 items."] });
  });

  it("check refunds and voids", async () => {
    expect(await errorsOf(() => deals.refund("user1", 1, { reason: "x".repeat(301) }))).toEqual({
      amount: ["Required."],
      refundDate: ["Required."],
      reason: ["Must be at most 300 characters."],
    });
    expect(await errorsOf(() => deals.refund("user1", 1, { amount: -5, refundDate: Today }))).toEqual({ amount: ["Must be greater than 0."] });
    expect(await errorsOf(() => deals.void("user1", 1, {}))).toEqual({});
    expect(await errorsOf(() => deals.void("user1", 1, undefined))).toEqual({});
    expect(await errorsOf(() => deals.void("user1", 1, { reason: "x".repeat(301) }))).toEqual({ reason: ["Must be at most 300 characters."] });
  });

  it("check the deal list filters", async () => {
    expect(Object.keys(await errorsOf(() => deals.list({ repId: "0", period: "03-2026", status: "Lost", pageSize: "101" })))).toEqual([
      "repId",
      "period",
      "status",
      "pageSize",
    ]);
    expect(await errorsOf(() => deals.list({ closedFrom: Today, closedTo: addDays(Today, -1) }))).toEqual({ closedTo: ["Must be on or after closedFrom."] });
  });
});

describe("month filters", () => {
  it("are checked on periods, statements and clawbacks", async () => {
    expect(await errorsOf(() => periods.list({ year: "1999" }))).toEqual({ year: ["Must be between 2000 and 2100."] });
    expect(await errorsOf(() => statements.list({ period: "2026-00" }))).toEqual({ period: [MonthMessage] });
    expect(Object.keys(await errorsOf(() => clawbacks.list({ period: "x", originalPeriod: "2026-13", dealId: "-1" }))).sort()).toEqual([
      "dealId",
      "originalPeriod",
      "period",
    ]);
    expect(await errorsOf(() => clawbacks.list({ repId: "1", period: "2026-03", originalPeriod: "2026-01" }))).toEqual({});
  });

  it("in routes are read or reported as field errors", async () => {
    expect(parseMonth("2026-03", "period").toString()).toBe("2026-03");
    expect(await errorsOf(() => parseMonth("2026-3", "period"))).toEqual({ period: [MonthMessage] });
    expect(await errorsOf(() => periods.get("March"))).toEqual({ period: [MonthMessage] });
    expect(await errorsOf(() => periods.run("user1", "2026-13"))).toEqual({ period: [MonthMessage] });
    expect(await errorsOf(() => periods.lock("user1", "2026-03"))).toEqual({});
  });
});

describe("audit queries", () => {
  it("keep their date range in order", async () => {
    expect(await errorsOf(() => audit.list({ from: Today, to: addDays(Today, -1) }))).toEqual({ to: ["Must be on or after from."] });
  });
});
