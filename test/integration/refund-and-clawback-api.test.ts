import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { ClawbackCreated } from "../../src/domain/clawbacks/clawback.js";
import { problem } from "./support/client.js";
import { day, February, January, March, startApp, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(async () => {
  await t.close();
});

/**
 * Rep A is on a marginal plan and rep B on a retroactive one. In January A sells 36,000 (an effective 3.89%) and B
 * 57,000 (6%), including a 30,000 deal they share 60/40. January is then locked.
 */
async function lockedJanuary(): Promise<{ a: number; b: number; deal: number }> {
  const standard = await t.api.activePlan();
  const senior = await t.api.activePlan("Retroactive", [
    [0, 4],
    [30_000, 6],
    [60_000, 9],
  ]);
  const a = (await t.api.rep(standard.id)).id;
  const b = (await t.api.rep(senior.id)).id;
  await t.api.deal(day(January, 3), 18_000, [a, 100]);
  const shared = await t.api.deal(day(January, 10), 30_000, [a, 60], [b, 40]);
  await t.api.deal(day(January, 15), 45_000, [b, 100]);
  await t.api.close(January);
  return { a, b, deal: shared.id };
}

describe("a refund after the lock", () => {
  it("is clawed back in the month of the refund", async () => {
    const { a, b, deal } = await lockedJanuary();
    const result = await t.api.refund(deal, 5_000, day(March, 6));
    expect(result.refund.createsClawback).toBe(true);
    expect([result.deal.commissionableAmount, result.deal.refundedAmount, result.deal.remainingAmount]).toEqual([30_000, 5_000, 25_000]);
    expect(result.clawbacks.map((c: any) => [c.repId, c.period, c.originalPeriod, c.refundedCredit, c.ratePercent, c.amount, c.refundId])).toEqual([
      [a, "2026-03", "2026-01", 3_000, 3.89, 116.7, result.refund.id],
      [b, "2026-03", "2026-01", 2_000, 6, 120, result.refund.id],
    ]);
    expect(result.outcome.startsWith("Period 2026-01 is locked, so the refund is clawed back in 2026-03: ")).toBe(true);
    expect(result.outcome).toContain("gives back 116.70 (3.89% of 3,000.00)");
  });

  it("raises ClawbackCreated for each clawback once saved", async () => {
    const { a, b, deal } = await lockedJanuary();
    const result = await t.api.refund(deal, 5_000, day(March, 6));
    const events = t.events.received<ClawbackCreated>("ClawbackCreated").sort((x, y) => x.repId - y.repId);
    expect(events.map((e) => e.clawbackId).sort()).toEqual(result.clawbacks.map((c: any) => c.id).sort());
    expect(events.map((e) => [e.repId, e.amount, e.period, e.originalPeriod, e.dealId])).toEqual([
      [a, 116.7, "2026-03", "2026-01", deal],
      [b, 120, "2026-03", "2026-01", deal],
    ]);
  });

  it("is deducted on the statement of the refund month", async () => {
    const { a, deal } = await lockedJanuary();
    await t.api.deal(day(March, 2), 24_000, [a, 100]);
    await t.api.refund(deal, 5_000, day(March, 6));
    await t.api.run(March);
    const statement = await t.api.statement(March, a);
    expect([statement.sales, statement.commission, statement.clawbackTotal, statement.netPayable]).toEqual([24_000, 800, 116.7, 683.3]);
    expect(statement.clawbacks.map((l: any) => [l.originalPeriod, l.refundedCredit, l.amount])).toEqual([["2026-01", 3_000, 116.7]]);
    expect(statement.summary.endsWith(`less clawbacks of 116.70 for ${statement.clawbacks[0].dealReference}; net 683.30.`)).toBe(true);
    expect((await t.api.statement(January, a)).clawbackTotal).toBe(0);
  });

  it("can leave a month owing", async () => {
    const { b, deal } = await lockedJanuary();
    await t.api.refund(deal, 30_000, day(February, 2));
    const run = await t.api.run(February);
    const statement = run.statements.find((s: any) => s.repId === b);
    expect([statement.commission, statement.clawbackTotal, statement.netPayable]).toEqual([0, 720, -720]);
    expect(run.period.totalNetPayable).toBe(-1_420.2);
  });

  it("marks a calculated month for another run", async () => {
    const { deal } = await lockedJanuary();
    await t.api.run(February);
    await t.api.refund(deal, 1_000, day(February, 20));
    const february = await t.api.period(February);
    expect([february.needsRerun, february.clawbackCount]).toEqual([true, 2]);
  });

  it("cannot be dated in a locked month", async () => {
    const { deal } = await lockedJanuary();
    await t.api.close(February);
    expect(problem(await t.api.postRefund(deal, 1_000, day(February, 20)), 422).code).toBe("period_locked");
    expect((await t.api.page("/api/clawbacks")).items).toEqual([]);
    expect((await t.client.getOk(`/api/deals/${deal}`)).refunds).toEqual([]);
  });

  it("claws back nothing from a rep who earned nothing", async () => {
    const threshold = await t.api.activePlan("Marginal", [
      [0, 0],
      [50_000, 5],
    ]);
    const rep = (await t.api.rep(threshold.id)).id;
    const deal = await t.api.deal(day(January, 5), 10_000, [rep, 100]);
    await t.api.close(January);
    const result = await t.api.refund(deal.id, 2_000, day(March, 2));
    expect(result.clawbacks).toEqual([]);
    expect(result.outcome).toBe(`Period 2026-01 is locked, but no rep earned commission on ${deal.reference} there, so nothing is clawed back.`);
  });

  it("claws back once for each of several refunds", async () => {
    const { a, deal } = await lockedJanuary();
    await t.api.refund(deal, 5_000, day(February, 6));
    await t.api.refund(deal, 5_000, day(March, 6));
    expect(problem(await t.api.postRefund(deal, 20_000.01, day(March, 7)), 422).code).toBe("refund_exceeds_deal");
    expect((await t.api.page(`/api/clawbacks?repId=${a}`)).items.map((c: any) => c.period)).toEqual(["2026-03", "2026-02"]);
  });
});

describe("a refund in an unlocked month", () => {
  it("changes the next run instead", async () => {
    const plan = await t.api.activePlan();
    const rep = (await t.api.rep(plan.id)).id;
    const deal = await t.api.deal(day(February, 8), 16_000, [rep, 100]);
    await t.api.run(February);
    const result = await t.api.refund(deal.id, 4_000, day(March, 1));
    expect((await t.api.period(February)).needsRerun).toBe(true);
    const rerun = await t.api.run(February);
    expect(result.clawbacks).toEqual([]);
    expect((await t.api.page("/api/clawbacks")).totalCount).toBe(0);
    expect([rerun.statements[0].sales, rerun.statements[0].commission]).toEqual([12_000, 360]);
  });
});

describe("the clawback list", () => {
  it("filters by rep, deal and month", async () => {
    const { a, b, deal } = await lockedJanuary();
    await t.api.refund(deal, 5_000, day(March, 6));
    const byRep = await t.api.page(`/api/clawbacks?repId=${b}`);
    expect(byRep.items.map((c: any) => c.amount)).toEqual([120]);
    expect((await t.api.page(`/api/clawbacks?dealId=${deal}&period=2026-03&originalPeriod=2026-01`)).totalCount).toBe(2);
    expect((await t.api.page("/api/clawbacks?period=2026-02")).items).toEqual([]);
    const one = await t.client.getOk(`/api/clawbacks/${byRep.items[0].id}`);
    expect([one.repId, one.amount]).toEqual([b, 120]);
    expect((await t.api.page(`/api/clawbacks?repId=${a}`)).totalCount).toBe(1);
    problem(await t.client.get("/api/clawbacks/99999"), 404);
  });
});
