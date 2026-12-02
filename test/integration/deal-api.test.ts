import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { day, dealRequest, February, January, March, startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

async function team(): Promise<[ann: number, ben: number]> {
  const plan = await t.api.activePlan();
  return [(await t.api.rep(plan.id)).id, (await t.api.rep(plan.id)).id];
}

const ids = (page: any): number[] => page.items.map((d: any) => d.id);

describe("the deal API", () => {
  it("books a deal in its month, split between reps", async () => {
    const [ann, ben] = await team();
    const response = await t.api.postDeal(day(March, 10), 30_000, [ann, 60], [ben, 40]);
    const deal = created(response);
    expect([deal.period, deal.status, deal.commissionableAmount, deal.remainingAmount]).toEqual(["2026-03", "Booked", 30_000, 30_000]);
    expect(deal.splits.map((s: any) => [s.repId, s.sharePercent, s.credited, s.repName])).toEqual([
      [ann, 60, 18_000, "Sales Rep 001"],
      [ben, 40, 12_000, "Sales Rep 001"],
    ]);
    expect(response.location).toBe(`/api/deals/${deal.id}`);
  });

  it("opens the month of a deal", async () => {
    const [ann] = await team();
    await t.api.deal(day(January, 20), 1_000, [ann, 100]);
    const period = await t.api.period(January);
    expect(period.status).toBe("Open");
    expect(period.dealCount).toBeGreaterThanOrEqual(1);
  });

  it("keeps references unique", async () => {
    const [ann] = await team();
    const request = dealRequest(Today, 500, [ann, 100]);
    created(await t.client.post("/api/deals", request));
    problem(await t.client.post("/api/deals", { ...request, reference: String(request["reference"]).toLowerCase() }), 409);
  });

  it("needs a split adding up to 100 without repeating a rep", async () => {
    const [ann, ben] = await team();
    expect(problem(await t.api.postDeal(Today, 1_000, [ann, 60], [ben, 30]), 422).code).toBe("split_not_100");
    expect(problem(await t.api.postDeal(Today, 1_000, [ann, 50], [ann, 50]), 422).code).toBe("duplicate_split_rep");
  });

  it("cannot credit unknown or inactive reps", async () => {
    const [ann, ben] = await team();
    ok(await t.client.post(`/api/reps/${ben}/deactivate`));
    problem(await t.api.postDeal(Today, 1_000, [ann, 50], [99999, 50]), 404);
    expect(problem(await t.api.postDeal(Today, 1_000, [ann, 50], [ben, 50]), 422).code).toBe("rep_inactive");
  });

  it("records a deal once it has closed", async () => {
    const [ann] = await team();
    expect(problem(await t.api.postDeal(addDays(Today, 1), 1_000, [ann, 100]), 422).code).toBe("close_date_in_future");
  });

  it("reports invalid fields together", async () => {
    const body = problem(
      await t.client.post("/api/deals", { reference: "D 1", description: "", amount: 0, closeDate: null, splits: [{ repId: null, sharePercent: 0 }] }),
      400,
    );
    expect(body.errors).toEqual({
      reference: ["Can only contain letters, digits and dashes."],
      description: ["Required."],
      amount: ["Must be greater than 0."],
      closeDate: ["Required."],
      "splits[0].repId": ["Required."],
      "splits[0].sharePercent": ["Must be greater than 0."],
    });
  });

  it("changes a deal and moves it to another month", async () => {
    const [ann, ben] = await team();
    const deal = await t.api.deal(day(March, 2), 10_000, [ann, 100]);
    const changed = ok(
      await t.client.put(`/api/deals/${deal.id}`, {
        description: "Renewal",
        amount: 12_000,
        closeDate: day(February, 27),
        splits: [
          { repId: ann, sharePercent: 50 },
          { repId: ben, sharePercent: 50 },
        ],
      }),
    );
    expect([changed.description, changed.amount, changed.period]).toEqual(["Renewal", 12_000, "2026-02"]);
    expect(changed.splits.map((s: any) => s.credited)).toEqual([6_000, 6_000]);
  });

  it("records a void with its reason, once", async () => {
    const [ann] = await team();
    const deal = await t.api.deal(Today, 1_000, [ann, 100]);
    const voided = ok(await t.client.as("user2").post(`/api/deals/${deal.id}/void`, { reason: "Entered twice" }));
    const again = await t.client.post(`/api/deals/${deal.id}/void`);
    const change = await t.client.put(`/api/deals/${deal.id}`, { description: "x", amount: 1, closeDate: Today, splits: [{ repId: ann, sharePercent: 100 }] });
    expect([voided.status, voided.voidedBy, voided.voidReason]).toEqual(["Voided", "user2", "Entered twice"]);
    expect(problem(again, 409).code).toBe("invalid_status_transition");
    expect(problem(change, 422).code).toBe("deal_voided");
  });

  it("lowers the commissionable amount for a refund in an open month", async () => {
    const [ann, ben] = await team();
    const deal = await t.api.deal(day(March, 2), 16_000, [ann, 50], [ben, 50]);
    const result = await t.api.refund(deal.id, 4_000, Today);
    expect(result.clawbacks).toEqual([]);
    expect(result.refund.createsClawback).toBe(false);
    expect([result.deal.refundedAmount, result.deal.commissionableAmount]).toEqual([4_000, 12_000]);
    expect(result.outcome).toBe(
      `Period 2026-03 is not locked, so the refund lowers the amount commission is paid on for ${deal.reference} to 12,000.00; run 2026-03 again to update its statements.`,
    );
  });

  it("limits refunds to what is left and dates them after the close", async () => {
    const [ann] = await team();
    const deal = await t.api.deal(day(March, 5), 1_000, [ann, 100]);
    expect(problem(await t.api.postRefund(deal.id, 1_000.01, Today), 422).code).toBe("refund_exceeds_deal");
    expect(problem(await t.api.postRefund(deal.id, 10, day(March, 4)), 422).code).toBe("refund_before_close");
    expect(problem(await t.api.postRefund(deal.id, 10, addDays(Today, 1)), 422).code).toBe("refund_in_future");
  });

  it("keeps a deal with refunds as it is", async () => {
    const [ann] = await team();
    const deal = await t.api.deal(day(March, 5), 1_000, [ann, 100]);
    await t.api.refund(deal.id, 100, Today);
    expect(problem(await t.client.post(`/api/deals/${deal.id}/void`), 422).code).toBe("deal_has_refunds");
    const read = await t.client.getOk(`/api/deals/${deal.id}`);
    expect(read.refunds.map((r: any) => [r.amount, r.recordedBy])).toEqual([[100, "user1"]]);
  });

  it("filters deals by rep, month, dates, status and refunds", async () => {
    const [ann, ben] = await team();
    const february = await t.api.deal(day(February, 3), 1_000, [ann, 100]);
    const shared = await t.api.deal(day(March, 3), 2_000, [ann, 50], [ben, 50]);
    const voided = await t.api.deal(day(March, 4), 3_000, [ann, 100]);
    ok(await t.client.post(`/api/deals/${voided.id}/void`));
    await t.api.refund(shared.id, 100, Today);
    expect(ids(await t.api.page(`/api/deals?repId=${ben}`))).toEqual([shared.id]);
    expect(ids(await t.api.page(`/api/deals?repId=${ann}&period=2026-02`))).toEqual([february.id]);
    expect(ids(await t.api.page(`/api/deals?repId=${ann}&closedFrom=2026-03-01&closedTo=2026-03-31`))).toEqual([voided.id, shared.id]);
    expect(ids(await t.api.page(`/api/deals?repId=${ann}&status=Voided`))).toEqual([voided.id]);
    expect(ids(await t.api.page(`/api/deals?repId=${ann}&hasRefunds=true`))).toEqual([shared.id]);
    expect(ids(await t.api.page(`/api/deals?repId=${ann}&hasRefunds=false`))).toEqual([voided.id, february.id]);
    expect(ids(await t.api.page(`/api/deals?search=${february.reference}`))).toEqual([february.id]);
  });

  it("checks the close date range of a deal list", async () => {
    const body = problem(await t.client.get("/api/deals?closedFrom=2026-03-10&closedTo=2026-03-01"), 400);
    expect(fieldErrors(body, "closedTo")).toEqual(["Must be on or after closedFrom."]);
  });

  it("pages deals, latest close first", async () => {
    const [ann] = await team();
    for (const d of [1, 2, 3]) {
      await t.api.deal(day(March, d), 100 * d, [ann, 100]);
    }
    const page = await t.api.page(`/api/deals?repId=${ann}&pageSize=2&page=1`);
    expect([page.totalCount, page.totalPages, page.hasNextPage]).toEqual([3, 2, true]);
    expect(page.items.map((d: any) => d.closeDate)).toEqual([day(March, 3), day(March, 2)]);
  });
});
