import { buildApp, type App } from "../../../src/api/app.js";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { SalesPeriod } from "../../../src/domain/common/sales-period.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

/** Monday 16 March 2026, 09:00 UTC. February 2026 is the latest month that can be locked. */
export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
export const March = new SalesPeriod(2026, 3);
export const February = new SalesPeriod(2026, 2);
export const January = new SalesPeriod(2026, 1);
export const December = new SalesPeriod(2025, 12);
export const EventTypes = ["PeriodCalculated", "PeriodLocked", "ClawbackCreated"] as const;

export function day(period: SalesPeriod, dayOfMonth: number): DateOnly {
  return addDays(period.start, dayOfMonth - 1);
}

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: CommissionApi;
  events: EventRecorder;
  close(): Promise<void>;
}

/**
 * The API on an in-memory database of its own with a clock that moves only when told to. Months are locked in order
 * across the whole database, so tests that run and lock months each start their own.
 */
export async function startApp(options: { seed?: boolean; actor?: string } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  const events = new EventRecorder();
  if (options.seed) {
    await seedSampleData(app.services, clock);
  }
  for (const type of EventTypes) {
    app.events.register(type, events.handle);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "user1");
  return { app, database, clock, client, api: new CommissionApi(client), events, close: () => app.server.close() };
}

type Tiers = [from: number, ratePercent: number][];
type Splits = [repId: number, sharePercent: number][];

/** A plan request with its own code: by default 3% to 20,000, 5% to 50,000 and 8% above. */
export function planRequest(method = "Marginal", tiers: Tiers = []): Record<string, unknown> {
  const list: Tiers = tiers.length === 0 ? [[0, 3], [20_000, 5], [50_000, 8]] : tiers;
  return { code: uniqueCode("PLAN"), name: "Plan", method, tiers: list.map(([from, ratePercent]) => ({ from, ratePercent })) };
}

export function dealRequest(closeDate: DateOnly, amount: number, ...splits: Splits): Record<string, unknown> {
  return { reference: uniqueCode("D-"), description: "Deal", amount, closeDate, splits: splits.map(([repId, sharePercent]) => ({ repId, sharePercent })) };
}

export class CommissionApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  as(actor: string): CommissionApi {
    return new CommissionApi(this.client.as(actor));
  }

  async createPlan(request = planRequest()): Promise<any> {
    return created(await this.client.post("/api/plans", request));
  }

  async activePlan(method = "Marginal", tiers: Tiers = []): Promise<any> {
    const plan = await this.createPlan(planRequest(method, tiers));
    return ok(await this.client.post(`/api/plans/${plan.id}/activate`));
  }

  postRep(code = uniqueCode("R")): Promise<ApiResponse> {
    return this.client.post("/api/reps", { code, name: "Sales Rep 001" });
  }

  /** A rep, on the given plan from the given month (December 2025 by default) when there is one. */
  async rep(planId?: number, from: SalesPeriod = December): Promise<any> {
    const rep = created(await this.postRep());
    return planId === undefined ? rep : this.assign(rep.id, planId, from);
  }

  postAssign(repId: number, planId: number, from: SalesPeriod): Promise<ApiResponse> {
    return this.client.post(`/api/reps/${repId}/plan`, { planId, effectiveFrom: from.toString() });
  }

  async assign(repId: number, planId: number, from: SalesPeriod): Promise<any> {
    return ok(await this.postAssign(repId, planId, from));
  }

  postDeal(closeDate: DateOnly, amount: number, ...splits: Splits): Promise<ApiResponse> {
    return this.client.post("/api/deals", dealRequest(closeDate, amount, ...splits));
  }

  async deal(closeDate: DateOnly, amount: number, ...splits: Splits): Promise<any> {
    return created(await this.postDeal(closeDate, amount, ...splits));
  }

  postRefund(dealId: number, amount: number, refundDate: DateOnly, reason: string | null = null): Promise<ApiResponse> {
    return this.client.post(`/api/deals/${dealId}/refunds`, { amount, refundDate, reason });
  }

  async refund(dealId: number, amount: number, refundDate: DateOnly): Promise<any> {
    return created(await this.postRefund(dealId, amount, refundDate));
  }

  postRun(period: SalesPeriod): Promise<ApiResponse> {
    return this.client.post(`/api/periods/${period}/run`);
  }

  async run(period: SalesPeriod): Promise<any> {
    return ok(await this.postRun(period));
  }

  postLock(period: SalesPeriod): Promise<ApiResponse> {
    return this.client.post(`/api/periods/${period}/lock`);
  }

  async lock(period: SalesPeriod): Promise<any> {
    return ok(await this.postLock(period));
  }

  async close(period: SalesPeriod): Promise<any> {
    await this.run(period);
    return this.lock(period);
  }

  async period(period: SalesPeriod): Promise<any> {
    return this.client.getOk(`/api/periods/${period}`);
  }

  async statement(period: SalesPeriod, repId: number): Promise<any> {
    const page = await this.page(`/api/statements?period=${period}&repId=${repId}`);
    if (page.items.length !== 1) {
      throw new Error(`Expected one ${period} statement for rep ${repId}, found ${page.items.length}.`);
    }
    return this.client.getOk(`/api/statements/${page.items[0].id}`);
  }

  async page(url: string): Promise<any> {
    return this.client.getOk(url);
  }
}
