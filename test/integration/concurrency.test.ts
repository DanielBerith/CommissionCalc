import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { PeriodCalculated } from "../../src/domain/periods/period-events.js";
import { problem } from "./support/client.js";
import { day, dealRequest, February, March, startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(async () => {
  await t.close();
});

async function rep(): Promise<number> {
  return (await t.api.rep((await t.api.activePlan()).id)).id;
}

const count = (responses: { status: number }[], status: number) => responses.filter((r) => r.status === status).length;

describe("requests at the same time", () => {
  it("book the same reference once", async () => {
    const r = await rep();
    const request = dealRequest(day(March, 2), 1_000, [r, 100]);
    const responses = await Promise.all([0, 1, 2, 3, 4, 5].map((i) => t.client.as(`user${i}`).post("/api/deals", request)));
    expect([count(responses, 201), count(responses, 409)]).toEqual([1, 5]);
  });

  it("run the same month one after another", async () => {
    const r = await rep();
    await t.api.deal(day(February, 2), 10_000, [r, 100]);
    const responses = await Promise.all([0, 1, 2, 3, 4].map((i) => t.api.as(`user${i}`).postRun(February)));
    expect(count(responses, 200)).toBe(5);
    expect((await t.api.period(February)).runCount).toBe(5);
    const statements = (await t.api.page("/api/statements?period=2026-02")).items;
    expect(statements.map((s: any) => [s.commission, s.runNumber])).toEqual([[300, 5]]);
    expect(t.events.received<PeriodCalculated>("PeriodCalculated").map((e) => e.runNumber).sort()).toEqual([1, 2, 3, 4, 5]);
  });

  it("either take a deal booked during a lock into the last run or refuse it", async () => {
    const r = await rep();
    await t.api.deal(day(February, 2), 10_000, [r, 100]);
    await t.api.run(February);
    const [lock, ...bookings] = await Promise.all([
      t.api.as("user9").postLock(February),
      ...[0, 1, 2, 3].map(() => t.api.postDeal(day(February, 20), 500, [r, 100])),
    ]);
    const booked = count(bookings, 201);
    const period = await t.api.period(February);
    if (lock?.status === 200) {
      expect(booked).toBe(0);
      expect(count(bookings, 422)).toBe(4);
    } else {
      expect(problem(lock, 422).code).toBe("period_needs_rerun");
      expect(booked).toBeGreaterThan(0);
      expect([period.status, period.needsRerun]).toEqual(["Calculated", true]);
    }
    expect(period.dealCount).toBe(1 + booked);
  });

  it("never refund more than the deal", async () => {
    const r = await rep();
    const deal = await t.api.deal(day(March, 2), 1_000, [r, 100]);
    const responses = await Promise.all([0, 1, 2, 3, 4].map(() => t.api.postRefund(deal.id, 300, Today)));
    expect([count(responses, 201), count(responses, 422)]).toEqual([3, 2]);
    const read = await t.client.getOk(`/api/deals/${deal.id}`);
    expect([read.refundedAmount, read.remainingAmount, read.refunds.length]).toEqual([900, 100, 3]);
  });
});
