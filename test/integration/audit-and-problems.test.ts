import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from "vitest";
import { fieldErrors, ok, problem } from "./support/client.js";
import { day, February, January, March, startApp, type TestApp } from "./support/harness.js";

describe("the audit trail", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(async () => {
    await t.close();
  });

  const audit = async (query: string) => t.api.page(`/api/audit?${query}`);

  it("records a deal with its splits", async () => {
    const plan = await t.api.activePlan();
    const [a, b] = [(await t.api.rep(plan.id)).id, (await t.api.rep(plan.id)).id];
    const deal = await t.api.as("user4").deal(day(March, 2), 10_000, [a, 70], [b, 30]);
    const entries = (await audit(`entityType=Deal&entityId=${deal.id}`)).items;
    expect(entries.map((e: any) => [e.action, e.summary, e.actor, e.changes.amount])).toEqual([["Created", "Deal created", "user4", 10_000]]);
    expect((await audit("entityType=DealSplit&actor=user4")).totalCount).toBe(2);
  });

  it("records runs and locks on the period and its statements", async () => {
    const plan = await t.api.activePlan();
    const rep = (await t.api.rep(plan.id)).id;
    await t.api.deal(day(February, 2), 10_000, [rep, 100]);
    await t.api.as("user5").run(February);
    await t.api.as("user6").lock(February);
    const summaries = async (query: string) => (await audit(query)).items.map((e: any) => e.summary);
    expect(await summaries("entityType=CommissionPeriod&actor=user6")).toEqual(["Status changed from Calculated to Locked"]);
    expect(await summaries("entityType=CommissionPeriod&actor=user5")).toContain("Status changed from Open to Calculated");
    expect(await summaries("entityType=CommissionStatement&actor=user5")).toEqual(["CommissionStatement created"]);
    expect(await summaries("entityType=CommissionStatement&actor=user6")).toEqual(["Status changed from Draft to Final"]);
  });

  it("records refunds, clawbacks and plan assignments", async () => {
    const plan = await t.api.activePlan();
    const rep = (await t.api.rep(plan.id)).id;
    const deal = await t.api.deal(day(January, 2), 10_000, [rep, 100]);
    await t.api.close(January);
    await t.api.as("user7").refund(deal.id, 1_000, day(March, 2));
    const refunds = (await audit("entityType=Refund&actor=user7")).items;
    expect(refunds.map((e: any) => [e.changes.createsClawback, e.changes.dealId])).toEqual([[true, deal.id]]);
    expect((await audit("entityType=Clawback&actor=user7")).items.map((e: any) => e.changes.amount)).toEqual([30]);
    expect((await audit("entityType=PlanAssignment&action=Created")).totalCount).toBe(1);
  });

  it("reads status and activity changes as sentences", async () => {
    const plan = await t.api.createPlan();
    ok(await t.client.post(`/api/plans/${plan.id}/activate`));
    const rep = await t.api.rep();
    ok(await t.client.post(`/api/reps/${rep.id}/deactivate`));
    expect((await audit(`entityType=CommissionPlan&entityId=${plan.id}`)).items.map((e: any) => e.summary)).toEqual([
      "Status changed from Draft to Active",
      "CommissionPlan created",
    ]);
    expect((await audit(`entityType=SalesRep&entityId=${rep.id}`)).items[0].summary).toBe("SalesRep deactivated");
  });

  it("does not record a save that changed nothing", async () => {
    const plan = await t.api.activePlan();
    const rep = (await t.api.rep(plan.id)).id;
    await t.api.deal(day(February, 2), 10_000, [rep, 100]);
    await t.api.run(February);
    const before = (await audit("entityType=CommissionStatement")).totalCount;
    await t.api.run(February);
    const statementUpdates = (await audit("entityType=CommissionStatement&action=Updated")).items;
    expect((await audit("entityType=CommissionStatement")).totalCount).toBe(before + statementUpdates.length);
    expect(statementUpdates.every((e: any) => Object.keys(e.changes).every((k) => ["runNumber", "calculatedAt"].includes(k)))).toBe(true);
  });
});

describe("problem responses", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(async () => {
    await t.close();
  });

  it.each(["/api/plans/99999", "/api/reps/99999", "/api/deals/99999", "/api/clawbacks/99999", "/api/statements/99999", "/api/periods/2030-01"])(
    "are a 404 for an unknown record: %s",
    async (url) => {
      expect(problem(await t.client.get(url), 404).detail).toMatch(/was not found\.$/);
    },
  );

  it.each([
    ["/api/deals", '{"reference":'],
    ["/api/plans", "[1,2]"],
    ["/api/plans", '{"code":"X","name":"X","method":"Flat","tiers":[]}'],
    ["/api/deals", '{"amount":"lots"}'],
  ])("are a 400 for an unreadable body: %s %s", async (url, body) => {
    problem(await t.client.raw("POST", url, body), 400);
  });

  it.each(["/api/deals?repId=abc", "/api/periods?status=Closed", "/api/statements?hasClawbacks=maybe", "/api/deals?closedFrom=2026-13-01", "/api/audit?action=Moved"])(
    "are a 400 for an unreadable query value: %s",
    async (url) => {
      problem(await t.client.get(url), 400);
    },
  );

  it.each([
    ["/api/deals?pageSize=0", "pageSize"],
    ["/api/statements?page=0", "page"],
    ["/api/clawbacks?pageSize=101", "pageSize"],
    ["/api/periods?year=2101", "year"],
    ["/api/statements?period=2026", "period"],
    ["/api/audit?from=2026-03-10&to=2026-03-01", "to"],
  ])("name the field of an out-of-range filter: %s", async (url, field) => {
    expect(fieldErrors(problem(await t.client.get(url), 400), field).length).toBeGreaterThan(0);
  });

  it("carry a code and a message for a broken rule", async () => {
    expect(problem(await t.client.post("/api/periods/2099-01/run"), 422)).toMatchObject({
      code: "period_not_started",
      title: "A business rule was broken.",
      detail: "Period 2099-01 has not started yet.",
    });
  });

  it("are a 400 for a body that is not JSON", async () => {
    expect(problem(await t.client.raw("POST", "/api/reps", "{ not json"), 400).title).toBe("The request could not be read.");
  });
});
