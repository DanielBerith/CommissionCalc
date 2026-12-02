import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { SalesPeriod } from "../../src/domain/common/sales-period.js";
import { created, fieldErrors, ok, problem, uniqueCode } from "./support/client.js";
import { January, March, planRequest, startApp, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

describe("the plan API", () => {
  it("adds a draft showing its tier ranges", async () => {
    const response = await t.client.post("/api/plans", {
      code: "std-x1",
      name: "Standard",
      method: "Marginal",
      tiers: [
        { from: 0, ratePercent: 3 },
        { from: 20_000, ratePercent: 5 },
      ],
    });
    const plan = created(response);
    expect([plan.code, plan.status, plan.repsOnPlan]).toEqual(["STD-X1", "Draft", 0]);
    expect(plan.tiers).toEqual([
      { from: 0, to: 20_000, ratePercent: 3 },
      { from: 20_000, to: null, ratePercent: 5 },
    ]);
    expect(plan.description).toBe("Marginal: 3% from 0.00 to 20,000.00; 5% from 20,000.00");
    expect(response.location).toBe(`/api/plans/${plan.id}`);
    const read = await t.client.getOk(`/api/plans/${plan.id}`);
    expect([read.code, read.description]).toEqual([plan.code, plan.description]);
  });

  it("keeps plan codes unique", async () => {
    const plan = await t.api.createPlan();
    problem(await t.client.post("/api/plans", { ...planRequest(), code: plan.code.toLowerCase() }), 409);
  });

  it("refuses tiers that break the rules with a code", async () => {
    const notZero = await t.client.post("/api/plans", planRequest("Marginal", [[100, 3]]));
    const descending = await t.client.post("/api/plans", planRequest("Marginal", [[0, 3], [10_000, 2]]));
    const unordered = await t.client.post("/api/plans", planRequest("Marginal", [[0, 3], [10_000, 4], [5_000, 5]]));
    expect(problem(notZero, 422).code).toBe("first_tier_not_zero");
    expect(problem(descending, 422).code).toBe("tier_rate_lower");
    expect(problem(unordered, 422).code).toBe("tiers_not_ascending");
  });

  it("changes a draft only", async () => {
    const plan = await t.api.createPlan();
    const update = { name: "Changed", method: "Retroactive", tiers: [{ from: 0, ratePercent: 2 }, { from: 10_000, ratePercent: 4 }] };
    const changed = ok(await t.client.put(`/api/plans/${plan.id}`, update));
    ok(await t.client.post(`/api/plans/${plan.id}/activate`));
    const refused = await t.client.put(`/api/plans/${plan.id}`, update);
    expect([changed.name, changed.method, changed.tiers.length]).toEqual(["Changed", "Retroactive", 2]);
    expect(problem(refused, 422).code).toBe("plan_not_draft");
  });

  it("activates and retires a plan once", async () => {
    const plan = await t.api.createPlan();
    const active = ok(await t.client.post(`/api/plans/${plan.id}/activate`));
    const again = await t.client.post(`/api/plans/${plan.id}/activate`);
    const retired = ok(await t.client.post(`/api/plans/${plan.id}/retire`));
    expect([active.status, active.allowedTransitions]).toEqual(["Active", ["Retired"]]);
    expect(problem(again, 409).code).toBe("invalid_status_transition");
    expect(retired.status).toBe("Retired");
    expect(retired.retiredAt).not.toBeNull();
  });

  it("cannot retire a draft", async () => {
    const plan = await t.api.createPlan();
    expect(problem(await t.client.post(`/api/plans/${plan.id}/retire`), 409).detail).toBe("Commission plan cannot move from Draft to Retired.");
  });

  it("copies a plan into a new draft with the same tiers", async () => {
    const plan = await t.api.activePlan("Retroactive", [
      [0, 4],
      [30_000, 6],
    ]);
    const code = uniqueCode("COPY");
    const response = await t.client.post(`/api/plans/${plan.id}/copy`, { code });
    const copy = created(response);
    expect([copy.code, copy.name, copy.status, copy.method]).toEqual([code, plan.name, "Draft", "Retroactive"]);
    expect(copy.tiers).toEqual(plan.tiers);
    expect(response.location).toBe(`/api/plans/${copy.id}`);
    problem(await t.client.post(`/api/plans/${plan.id}/copy`, { code }), 409);
  });

  it("shows the commission on given sales tier by tier", async () => {
    const plan = await t.api.createPlan();
    const result = await t.client.getOk(`/api/plans/${plan.id}/calculate?sales=62000`);
    expect([result.sales, result.commission, result.effectiveRate]).toEqual([62_000, 3_060, 4.94]);
    expect(result.lines.map((l: any) => l.commission)).toEqual([600, 1_500, 960]);
  });

  it("needs sales of zero or more to calculate", async () => {
    const plan = await t.api.createPlan();
    expect(fieldErrors(problem(await t.client.get(`/api/plans/${plan.id}/calculate`), 400), "sales")).toEqual(["Required."]);
    expect(fieldErrors(problem(await t.client.get(`/api/plans/${plan.id}/calculate?sales=-1`), 400), "sales")).toEqual(["Must be at least 0."]);
    problem(await t.client.get("/api/plans/99999/calculate?sales=10"), 404);
  });

  it("filters plans by search, status and method", async () => {
    const marker = uniqueCode("FIND");
    const draft = await t.api.createPlan({ ...planRequest(), code: `${marker}-A` });
    const active = await t.api.createPlan({ ...planRequest("Retroactive"), code: `${marker}-B` });
    ok(await t.client.post(`/api/plans/${active.id}/activate`));
    expect((await t.api.page(`/api/plans?search=${marker.toLowerCase()}`)).totalCount).toBe(2);
    expect((await t.api.page(`/api/plans?search=${marker}&status=Draft`)).items.map((p: any) => p.id)).toEqual([draft.id]);
    expect((await t.api.page(`/api/plans?search=${marker}&method=retroactive`)).items.map((p: any) => p.id)).toEqual([active.id]);
  });

  it("counts the reps on a plan in the current month", async () => {
    const plan = await t.api.activePlan();
    await t.api.rep(plan.id, January);
    await t.api.rep(plan.id, new SalesPeriod(2026, 4));
    expect((await t.client.getOk(`/api/plans/${plan.id}`)).repsOnPlan).toBe(1);
  });
});

describe("the rep API", () => {
  it("adds an active rep without a plan, with a unique code", async () => {
    const code = uniqueCode("r-");
    const response = await t.api.postRep(code);
    const rep = created(response);
    expect([rep.code, rep.isActive, rep.currentPlanId, rep.assignments]).toEqual([code.toUpperCase(), true, null, []]);
    expect(response.location).toBe(`/api/reps/${rep.id}`);
    problem(await t.api.postRep(code), 409);
  });

  it("renames a rep", async () => {
    const rep = await t.api.rep();
    expect(ok(await t.client.put(`/api/reps/${rep.id}`, { name: "Sales Rep 777" })).name).toBe("Sales Rep 777");
  });

  it("deactivates and activates a rep once each", async () => {
    const rep = await t.api.rep();
    const inactive = ok(await t.client.post(`/api/reps/${rep.id}/deactivate`));
    const twice = await t.client.post(`/api/reps/${rep.id}/deactivate`);
    const active = ok(await t.client.post(`/api/reps/${rep.id}/activate`));
    expect(inactive.isActive).toBe(false);
    expect(problem(twice, 422).code).toBe("rep_already_inactive");
    expect(active.isActive).toBe(true);
  });

  it("assigns plans from a month and shows the one in force", async () => {
    const [standard, senior] = [await t.api.activePlan(), await t.api.activePlan()];
    const rep = await t.api.rep(standard.id, January);
    const promoted = await t.api.assign(rep.id, senior.id, new SalesPeriod(2026, 4));
    expect([promoted.currentPlanId, promoted.currentPlanCode]).toEqual([standard.id, standard.code]);
    expect(promoted.assignments.map((a: any) => [a.effectiveFrom, a.planCode, a.assignedBy])).toEqual([
      ["2026-01", standard.code, "user1"],
      ["2026-04", senior.code, "user1"],
    ]);
  });

  it("assigns active plans only", async () => {
    const draft = await t.api.createPlan();
    const rep = await t.api.rep();
    expect(problem(await t.api.postAssign(rep.id, draft.id, March), 422).code).toBe("plan_not_active");
  });

  it("refuses the plan already in force", async () => {
    const plan = await t.api.activePlan();
    const rep = await t.api.rep(plan.id, January);
    expect(problem(await t.api.postAssign(rep.id, plan.id, March), 422).code).toBe("plan_already_assigned");
  });

  it("needs a known rep and plan and a month to assign", async () => {
    const rep = await t.api.rep();
    problem(await t.api.postAssign(rep.id, 99999, March), 404);
    const badMonth = await t.client.post(`/api/reps/${rep.id}/plan`, { planId: 1, effectiveFrom: "March" });
    expect(fieldErrors(problem(badMonth, 400), "effectiveFrom")).toEqual(["Must be a month in the form yyyy-MM."]);
    problem(await t.api.postAssign(99999, 1, March), 404);
  });

  it("filters reps by current plan, activity and search", async () => {
    const plan = await t.api.activePlan();
    const onPlan = await t.api.rep(plan.id, January);
    const later = await t.api.rep(plan.id, new SalesPeriod(2026, 5));
    const left = await t.api.rep(plan.id, January);
    ok(await t.client.post(`/api/reps/${left.id}/deactivate`));
    const ids = (page: any) => page.items.map((r: any) => r.id).sort((a: number, b: number) => a - b);
    expect(ids(await t.api.page(`/api/reps?planId=${plan.id}`))).toEqual([onPlan.id, left.id]);
    expect(ids(await t.api.page(`/api/reps?planId=${plan.id}&isActive=true`))).toEqual([onPlan.id]);
    expect(ids(await t.api.page(`/api/reps?hasPlan=false&search=${later.code}`))).toEqual([later.id]);
    expect(ids(await t.api.page(`/api/reps?hasPlan=true&search=${later.code}`))).toEqual([]);
    expect(ids(await t.api.page(`/api/reps?search=${onPlan.code.toLowerCase()}`))).toEqual([onPlan.id]);
  });

  it("cannot ask for a plan and for no plan at once", async () => {
    expect(fieldErrors(problem(await t.client.get("/api/reps?planId=1&hasPlan=false"), 400), "hasPlan")).toEqual(["Cannot be false together with planId."]);
  });
});
