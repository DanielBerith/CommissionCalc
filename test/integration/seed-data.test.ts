import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from "vitest";
import { seedSampleData } from "../../src/infrastructure/seeding/sample-data.js";
import { February, March, startApp, type TestApp } from "./support/harness.js";

/** The sample data, entered relative to the test clock: M is March 2026, so M-3 is December 2025. */
describe("the sample data", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ seed: true });
  });

  afterAll(async () => {
    await t.close();
  });

  const items = async (url: string): Promise<any[]> => (await t.api.page(url)).items;

  it("has two locked months, one needing another run and the current one open", async () => {
    const periods = await items("/api/periods");
    expect(periods.map((p) => [p.period, p.status, p.needsRerun, p.runCount])).toEqual([
      ["2026-03", "Open", false, 0],
      ["2026-02", "Calculated", true, 1],
      ["2026-01", "Locked", false, 2],
      ["2025-12", "Locked", false, 1],
    ]);
    expect(periods.map((p) => p.totalCommission)).toEqual([0, 2_850, 9_185, 6_140]);
    expect(periods.map((p) => p.clawbackCount)).toEqual([1, 2, 0, 0]);
  });

  it("pays each plan as set up in the first locked month", async () => {
    const statements = await items("/api/statements?period=2025-12");
    expect(statements.map((s) => [s.repCode, s.planCode, s.sales, s.commission, s.status])).toEqual([
      ["R-001", "STD", 36_000, 1_400, "Final"],
      ["R-002", "SENIOR", 57_000, 3_420, "Final"],
      ["R-003", "STD", 22_000, 700, "Final"],
      ["R-004", "LEGACY", 12_000, 350, "Final"],
      ["R-005", "STD", 9_000, 270, "Final"],
    ]);
  });

  it("lowered a deal in its own month for a refund before the lock", async () => {
    const [deal] = await items("/api/deals?search=D-1008");
    const r003 = (await items("/api/statements?period=2026-01")).find((s) => s.repCode === "R-003");
    expect([deal.amount, deal.commissionableAmount, deal.refunds[0].createsClawback]).toEqual([16_000, 12_000, false]);
    expect([r003.sales, r003.commission, r003.runNumber]).toEqual([9_000, 270, 2]);
  });

  it("clawed back refunds after the lock in later months", async () => {
    expect((await items("/api/clawbacks")).map((c) => [c.dealReference, c.repCode, c.period, c.originalPeriod, c.amount])).toEqual([
      ["D-1010", "R-005", "2026-03", "2026-01", 225],
      ["D-1002", "R-001", "2026-02", "2025-12", 116.7],
      ["D-1002", "R-002", "2026-02", "2025-12", 120],
    ]);
  });

  it("shows the clawbacks in the month needing a run but not its late deal", async () => {
    const statements = await items("/api/statements?period=2026-02");
    const r001 = statements.find((s) => s.repCode === "R-001");
    const r004 = statements.find((s) => s.repCode === "R-004");
    expect([r001.sales, r001.commission, r001.clawbackTotal, r001.netPayable]).toEqual([24_000, 800, 116.7, 683.3]);
    expect([r004.planCode, r004.commission]).toEqual(["STD", 650]);
    const credited = (await t.client.getOk(`/api/statements/${r001.id}`)).deals.map((l: any) => l.dealId);
    const late = (await items("/api/deals?period=2026-02&status=Booked")).filter(
      (d) => d.splits.some((s: any) => s.repCode === "R-001") && !credited.includes(d.id),
    );
    expect(late.map((d) => d.reference)).toEqual(["D-1016"]);
  });

  it("covers both methods, a retired plan and a draft", async () => {
    const plans = await items("/api/plans");
    expect(plans.map((p) => [p.code, p.status, p.method, p.repsOnPlan])).toEqual([
      ["SENIOR", "Active", "Retroactive", 2],
      ["STD", "Active", "Marginal", 3],
      ["STD-NEXT", "Draft", "Marginal", 0],
      ["LEGACY", "Retired", "Marginal", 0],
    ]);
  });

  it("covers a promotion, a plan change, a leaver and a rep without a plan", async () => {
    const reps = new Map((await items("/api/reps")).map((r) => [r.code, r]));
    expect(reps.get("R-003").assignments.map((a: any) => a.planCode)).toEqual(["STD", "SENIOR"]);
    expect(reps.get("R-004").assignments.map((a: any) => a.planCode)).toEqual(["LEGACY", "STD"]);
    expect(reps.get("R-005").isActive).toBe(false);
    expect(reps.get("R-006").currentPlanCode).toBeNull();
    expect([...reps.values()].map((r) => r.name)).toEqual(["Sales Rep 001", "Sales Rep 002", "Sales Rep 003", "Sales Rep 004", "Sales Rep 005", "Sales Rep 006"]);
  });

  it("has deals with splits, a void and both kinds of refund", async () => {
    const deals = await items("/api/deals?pageSize=50");
    expect(deals).toHaveLength(18);
    expect(deals.filter((d) => d.status === "Voided").map((d) => d.reference)).toEqual(["D-1015"]);
    expect(deals.filter((d) => d.splits.length === 2)).toHaveLength(5);
    expect(
      deals
        .filter((d) => d.refunds.length > 0)
        .map((d) => d.reference)
        .sort(),
    ).toEqual(["D-1002", "D-1008", "D-1010"]);
    expect(deals.filter((d) => d.period === "2026-03")).toHaveLength(2);
  });

  it("is not added twice", async () => {
    expect(await seedSampleData(t.app.services, t.clock)).toBe(false);
    expect((await t.api.page("/api/deals")).totalCount).toBe(18);
  });
});

describe("working with the sample data", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp({ seed: true });
  });

  afterEach(async () => {
    await t.close();
  });

  it("takes the late deal in when the month needing it is run and locked", async () => {
    const run = await t.api.run(February);
    const locked = await t.api.lock(February);
    const r001 = run.statements.find((s: any) => s.repCode === "R-001");
    expect([r001.sales, r001.commission, r001.netPayable]).toEqual([30_500, 1_125, 1_008.3]);
    expect([run.statementsRemoved, locked.status]).toEqual([1, "Locked"]);
  });

  it("charges the clawback in the current month to the rep who left", async () => {
    const run = await t.api.run(March);
    const leaver = run.statements.find((s: any) => s.repCode === "R-005");
    expect([leaver.commission, leaver.clawbackTotal, leaver.netPayable]).toEqual([0, 225, -225]);
    expect(run.statements.find((s: any) => s.repCode === "R-003").planCode).toBe("SENIOR");
    expect(run.statements.some((s: any) => s.repCode === "R-006")).toBe(false);
  });
});
