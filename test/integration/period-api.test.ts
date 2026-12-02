import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { SalesPeriod } from "../../src/domain/common/sales-period.js";
import type { PeriodCalculated, PeriodLocked } from "../../src/domain/periods/period-events.js";
import { fieldErrors, ok, problem } from "./support/client.js";
import { day, December, February, January, March, startApp, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(async () => {
  await t.close();
});

async function team(): Promise<{ plan: number; a: number; b: number }> {
  const plan = await t.api.activePlan();
  return { plan: plan.id, a: (await t.api.rep(plan.id)).id, b: (await t.api.rep(plan.id)).id };
}

const seniorTiers: [number, number][] = [
  [0, 4],
  [30_000, 6],
];

describe("running a month", () => {
  it("makes a draft statement per rep", async () => {
    const { a, b } = await team();
    await t.api.deal(day(February, 3), 18_000, [a, 100]);
    await t.api.deal(day(February, 10), 30_000, [a, 60], [b, 40]);
    const run = await t.api.run(February);
    const p = run.period;
    expect([p.status, p.runCount, p.needsRerun, p.statementCount, p.totalCommission, p.dealCount, p.dealAmount]).toEqual([
      "Calculated",
      1,
      false,
      2,
      1_760,
      2,
      48_000,
    ]);
    expect([run.statementsCreated, run.statementsRecalculated, run.statementsRemoved]).toEqual([2, 0, 0]);
    expect(run.statements.map((s: any) => [s.repId, s.sales, s.commission, s.status]).sort((x: any, y: any) => x[0] - y[0])).toEqual([
      [a, 36_000, 1_400, "Draft"],
      [b, 12_000, 360, "Draft"],
    ]);
  });

  it("raises PeriodCalculated", async () => {
    const { a } = await team();
    await t.api.deal(day(February, 3), 10_000, [a, 100]);
    await t.api.as("user2").run(February);
    const events = t.events.received<PeriodCalculated>("PeriodCalculated");
    expect(events.map((e) => [e.period, e.runNumber, e.statementCount, e.totalCommission, e.calculatedBy])).toEqual([["2026-02", 1, 2, 300, "user2"]]);
  });

  it("again replaces the figures of each statement", async () => {
    const { a, b } = await team();
    await t.api.deal(day(February, 3), 10_000, [a, 100]);
    await t.api.run(February);
    await t.api.deal(day(February, 4), 15_000, [a, 100]);
    ok(await t.client.post(`/api/reps/${b}/deactivate`));
    const rerun = await t.api.run(February);
    expect([rerun.period.runCount, rerun.statementsCreated, rerun.statementsRecalculated, rerun.statementsRemoved]).toEqual([2, 0, 1, 1]);
    expect(rerun.statements.map((s: any) => [s.repId, s.sales, s.commission, s.runNumber])).toEqual([[a, 25_000, 850, 2]]);
    expect((await t.api.page(`/api/statements?repId=${b}`)).items).toEqual([]);
  });

  it("is stopped by a rep with deals but no plan", async () => {
    const rep = await t.api.rep();
    await t.api.deal(day(February, 3), 1_000, [rep.id, 100]);
    const body = problem(await t.api.postRun(February), 422);
    expect([body.code, body.detail]).toEqual(["rep_without_plan", `${rep.code} has deals in 2026-02 but no commission plan for it; assign a plan first.`]);
    const period = await t.api.period(February);
    expect([period.status, period.runCount]).toEqual(["Open", 0]);
    expect(t.events.received("PeriodCalculated")).toEqual([]);
  });

  it("keeps paying reps on a retired plan", async () => {
    const { plan, a } = await team();
    ok(await t.client.post(`/api/plans/${plan}/retire`));
    await t.api.deal(day(March, 3), 30_000, [a, 100]);
    const run = await t.api.run(March);
    expect(run.statements.find((s: any) => s.repId === a).commission).toBe(1_100);
  });

  it("cannot reach a future month and needs months written yyyy-MM", async () => {
    expect(problem(await t.api.postRun(new SalesPeriod(2026, 4)), 422).code).toBe("period_not_started");
    expect(fieldErrors(problem(await t.client.post("/api/periods/2026-4/run"), 400), "period")).toEqual(["Must be a month in the form yyyy-MM."]);
    problem(await t.client.get("/api/periods/2026-02"), 404);
  });
});

describe("locking a month", () => {
  it("needs another run after a change", async () => {
    const { a } = await team();
    await t.api.close(January);
    await t.api.run(February);
    await t.api.deal(day(February, 20), 5_000, [a, 100]);
    expect((await t.api.period(February)).needsRerun).toBe(true);
    expect(problem(await t.api.postLock(February), 422).code).toBe("period_needs_rerun");
    await t.api.run(February);
    expect((await t.api.lock(February)).status).toBe("Locked");
  });

  it("makes the statements final and raises PeriodLocked", async () => {
    const { a } = await team();
    await t.api.deal(day(February, 3), 10_000, [a, 100]);
    await t.api.run(February);
    const locked = await t.api.as("user3").lock(February);
    expect([locked.status, locked.lockedBy, locked.allowedTransitions]).toEqual(["Locked", "user3", []]);
    const statement = await t.api.statement(February, a);
    expect(statement.status).toBe("Final");
    expect(statement.finalizedAt).not.toBeNull();
    const events = t.events.received<PeriodLocked>("PeriodLocked");
    expect(events.map((e) => [e.period, e.totalCommission, e.lockedBy])).toEqual([["2026-02", 300, "user3"]]);
  });

  it("goes in calendar order", async () => {
    const { a } = await team();
    await t.api.deal(day(January, 3), 1_000, [a, 100]);
    await t.api.run(January);
    await t.api.run(February);
    const body = problem(await t.api.postLock(February), 422);
    expect([body.code, body.detail]).toEqual(["earlier_period_unlocked", "Period 2026-01 has commission activity and must be locked before 2026-02."]);
    await t.api.lock(January);
    await t.api.lock(February);
  });

  it("waits until the month has ended", async () => {
    await team();
    await t.api.run(March);
    expect(problem(await t.api.postLock(March), 422).code).toBe("period_not_ended");
    t.clock.set(new Date("2026-04-01T08:00:00Z"));
    expect((await t.api.lock(March)).status).toBe("Locked");
  });

  it("needs a run first", async () => {
    const { a } = await team();
    await t.api.deal(day(February, 3), 1_000, [a, 100]);
    expect(problem(await t.api.postLock(February), 409).code).toBe("invalid_status_transition");
    problem(await t.api.postLock(January), 404);
  });

  it("stops further runs", async () => {
    await team();
    await t.api.close(February);
    expect(problem(await t.api.postRun(February), 409).detail).toBe("Commission period cannot move from Locked to Calculated.");
  });

  it("stops new deals, changes and voids in the month and before it", async () => {
    const { a } = await team();
    const february = await t.api.deal(day(February, 3), 1_000, [a, 100]);
    const march = await t.api.deal(day(March, 3), 1_000, [a, 100]);
    await t.api.close(February);
    expect(problem(await t.api.postDeal(day(February, 9), 1_000, [a, 100]), 422).detail).toBe(
      "Period 2026-02 is locked; deals, refunds and plans in it can no longer change.",
    );
    expect(problem(await t.api.postDeal(day(January, 9), 1_000, [a, 100]), 422).code).toBe("period_locked");
    const moving = await t.client.put(`/api/deals/${march.id}`, { description: "Deal", amount: 1_000, closeDate: day(February, 9), splits: [{ repId: a, sharePercent: 100 }] });
    expect(problem(moving, 422).code).toBe("period_locked");
    expect(problem(await t.client.post(`/api/deals/${february.id}/void`), 422).code).toBe("period_locked");
    expect((await t.client.getOk(`/api/deals/${march.id}`)).closeDate).toBe(day(March, 3));
  });

  it("stops a plan change reaching back into the month", async () => {
    const { a } = await team();
    const senior = await t.api.activePlan("Retroactive", seniorTiers);
    await t.api.close(February);
    expect(problem(await t.api.postAssign(a, senior.id, February), 422).code).toBe("assignment_in_locked_period");
    expect((await t.api.assign(a, senior.id, March)).assignments.at(-1).planCode).toBe(senior.code);
  });
});

describe("a plan change", () => {
  it("marks calculated months from then on for another run", async () => {
    const { a } = await team();
    const senior = await t.api.activePlan("Retroactive", seniorTiers);
    await t.api.deal(day(February, 3), 10_000, [a, 100]);
    await t.api.run(January);
    await t.api.run(February);
    await t.api.assign(a, senior.id, February);
    expect((await t.api.period(February)).needsRerun).toBe(true);
    expect((await t.api.period(January)).needsRerun).toBe(false);
    const rerun = await t.api.run(February);
    const statement = rerun.statements.find((s: any) => s.repId === a);
    expect([statement.planCode, statement.commission]).toEqual([senior.code, 400]);
  });
});

describe("period and statement lists", () => {
  it("show periods newest first, filtered", async () => {
    await team();
    await t.api.close(December);
    await t.api.close(January);
    await t.api.run(February);
    const months = async (url: string) => (await t.api.page(url)).items.map((p: any) => p.period);
    expect(await months("/api/periods")).toEqual(["2026-02", "2026-01", "2025-12"]);
    expect(await months("/api/periods?status=Locked")).toEqual(["2026-01", "2025-12"]);
    expect(await months("/api/periods?year=2025")).toEqual(["2025-12"]);
    expect(await months("/api/periods?needsRerun=false&status=Calculated")).toEqual(["2026-02"]);
  });

  it("filter statements by month, rep, status and plan", async () => {
    const { plan, a, b } = await team();
    await t.api.deal(day(January, 3), 1_000, [a, 100]);
    await t.api.close(January);
    await t.api.run(February);
    expect((await t.api.page("/api/statements")).totalCount).toBe(4);
    expect((await t.api.page("/api/statements?period=2026-01&status=Final")).totalCount).toBe(2);
    expect((await t.api.page(`/api/statements?repId=${b}&status=Draft`)).items.map((s: any) => s.period)).toEqual(["2026-02"]);
    expect((await t.api.page(`/api/statements?planId=${plan}`)).totalCount).toBe(4);
    expect((await t.api.page("/api/statements?hasClawbacks=true")).items).toEqual([]);
    expect((await t.api.page("/api/statements?hasClawbacks=false")).totalCount).toBe(4);
  });

  it("show a statement with its deals, tiers and summary", async () => {
    const { a, b } = await team();
    const deal = await t.api.deal(day(February, 10), 30_000, [a, 60], [b, 40]);
    await t.api.deal(day(February, 3), 18_000, [a, 100]);
    await t.api.run(February);
    const statement = await t.api.statement(February, a);
    expect([statement.sales, statement.commission, statement.effectiveRate, statement.netPayable]).toEqual([36_000, 1_400, 3.89, 1_400]);
    expect(statement.deals.map((d: any) => d.credited)).toEqual([18_000, 18_000]);
    expect([statement.deals[1].reference, statement.deals[1].sharePercent, statement.deals[1].dealAmount]).toEqual([deal.reference, 60, 30_000]);
    expect(statement.tiers.map((l: any) => l.amount)).toEqual([20_000, 16_000, 0]);
    expect(statement.summary).toBe(
      `Sales 36,000.00 from 2 deals; plan ${statement.planCode} (Marginal): 3% on 20,000.00 + 5% on 16,000.00 = 1,400.00; net 1,400.00.`,
    );
    problem(await t.client.get("/api/statements/99999"), 404);
  });
});
