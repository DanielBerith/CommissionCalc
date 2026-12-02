import type { Clock } from "../../application/common/ports.js";
import { SystemActor } from "../../application/common/ports.js";
import type { Services } from "../../application/services.js";
import { addDays, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { SalesPeriod } from "../../domain/common/sales-period.js";
import type { TierMethod } from "../../domain/plans/tier-calculator.js";

type Tiers = [from: number, ratePercent: number][];

/**
 * Loads sample data into an empty database through the services, so runs, locks and clawbacks are worked out as they
 * would be through the API. Months are relative to the current one (M): M-3 and M-2 are locked, M-2 run twice around
 * a refund; M-1 is calculated but needs another run; M is open. Returns false if data exists.
 */
export async function seedSampleData(services: Services, clock: Clock): Promise<boolean> {
  if (services.plans.list({ pageSize: "1" }).totalCount > 0) {
    return false;
  }
  await new Seeder(services, clock).run();
  return true;
}

class Seeder {
  readonly #services: Services;
  readonly #today: DateOnly;
  readonly #current: SalesPeriod;
  readonly #plans = new Map<string, number>();
  readonly #reps = new Map<string, number>();
  readonly #deals = new Map<string, number>();

  constructor(services: Services, clock: Clock) {
    this.#services = services;
    this.#today = dateOf(clock.now());
    this.#current = SalesPeriod.of(this.#today);
  }

  async run(): Promise<void> {
    const { periods, plans, deals, reps } = this.#services;
    const [m3, m2, m1] = [this.#current.plus(-3), this.#current.plus(-2), this.#current.plus(-1)];
    await this.#seedPlans();
    await this.#seedReps(m3);

    await this.#deal("D-1001", "Annual licence renewal, Customer A", 18_000, m3, 3, [["R-001", 100]]);
    await this.#deal("D-1002", "Hardware rollout, Customer B", 30_000, m3, 10, [["R-001", 60], ["R-002", 40]]);
    await this.#deal("D-1003", "Support contract, Customer C", 45_000, m3, 15, [["R-002", 100]]);
    await this.#deal("D-1004", "Training package, Customer D", 12_000, m3, 20, [["R-004", 100]]);
    await this.#deal("D-1005", "Starter licences, Customer E", 9_000, m3, 22, [["R-005", 100]]);
    await this.#deal("D-1006", "Consulting days, Customer F", 22_000, m3, 25, [["R-003", 100]]);
    await this.#deal("D-1007", "Platform upgrade, Customer G", 55_000, m2, 5, [["R-001", 100]]);
    await this.#deal("D-1008", "Extra seats, Customer H", 16_000, m2, 8, [["R-003", 50], ["R-004", 50]]);
    await this.#deal("D-1009", "Multi-year agreement, Customer I", 62_000, m2, 12, [["R-002", 100]]);
    await this.#deal("D-1010", "Add-on module, Customer J", 7_500, m2, 18, [["R-005", 100]]);
    await this.#deal("D-1011", "Data migration, Customer K", 10_000, m2, 25, [["R-001", 70], ["R-003", 30]]);
    await periods.run(SystemActor, m3.toString());
    await periods.lock(SystemActor, m3.toString());

    // M-2 is run, then a refund lowers one of its deals before the lock, so it is run again.
    await periods.run(SystemActor, m2.toString());
    await this.#refund("D-1008", 4_000, addDays(m2.start, 19), "Four seats returned");
    await periods.run(SystemActor, m2.toString());
    await periods.lock(SystemActor, m2.toString());

    await this.#assign("R-004", "STD", m1);
    await plans.retire(SystemActor, this.#id(this.#plans, "LEGACY"));
    // D-1002's month is locked, so its refund creates clawbacks in the month of the refund.
    await this.#refund("D-1002", 5_000, addDays(m1.start, 5), "Part of the hardware returned");
    await this.#deal("D-1012", "Renewal with upgrade, Customer L", 24_000, m1, 4, [["R-001", 100]]);
    await this.#deal("D-1013", "Enterprise licence, Customer M", 40_000, m1, 9, [["R-002", 50], ["R-003", 50]]);
    await this.#deal("D-1014", "Managed service, Customer N", 21_000, m1, 14, [["R-004", 100]]);
    await this.#deal("D-1015", "Pilot project, Customer O", 8_000, m1, 16, [["R-003", 100]]);
    await deals.void(SystemActor, this.#id(this.#deals, "D-1015"), { reason: "Customer cancelled before the order was confirmed" });
    await periods.run(SystemActor, m1.toString());

    await this.#deal("D-1016", "Small expansion, Customer P", 6_500, m1, 27, [["R-001", 100]]);
    await this.#refund("D-1010", 7_500, this.#today, "Module returned in full");
    await this.#assign("R-003", "SENIOR", this.#current);
    await this.#deal("D-1017", "Licence renewal, Customer Q", 14_000, this.#current, 1, [["R-003", 100]]);
    await this.#deal("D-1018", "Hosting contract, Customer R", 26_000, this.#current, Number(this.#today.slice(8)), [
      ["R-002", 80],
      ["R-001", 20],
    ]);
    await reps.deactivate(SystemActor, this.#id(this.#reps, "R-005"));
  }

  async #seedPlans(): Promise<void> {
    const { plans } = this.#services;
    await this.#plan("STD", "Standard plan", "Marginal", [[0, 3], [20_000, 5], [50_000, 8]]);
    await this.#plan("SENIOR", "Senior plan", "Retroactive", [[0, 4], [30_000, 6], [60_000, 9]]);
    await this.#plan("LEGACY", "Legacy plan, no commission on the first 5,000", "Marginal", [[0, 0], [5_000, 5]]);
    for (const code of ["STD", "SENIOR", "LEGACY"]) {
      await plans.activate(SystemActor, this.#id(this.#plans, code));
    }
    const next = await plans.copy(SystemActor, this.#id(this.#plans, "STD"), { code: "STD-NEXT", name: "Standard plan, next year" });
    await plans.update(SystemActor, next.id, { name: "Standard plan, next year", method: "Marginal", tiers: tiers([[0, 3], [25_000, 5.5], [60_000, 8.5]]) });
    this.#plans.set("STD-NEXT", next.id);
  }

  async #seedReps(from: SalesPeriod): Promise<void> {
    const assignments: [string, string | null][] = [
      ["R-001", "STD"],
      ["R-002", "SENIOR"],
      ["R-003", "STD"],
      ["R-004", "LEGACY"],
      ["R-005", "STD"],
      ["R-006", null],
    ];
    for (const [code, plan] of assignments) {
      const rep = await this.#services.reps.create(SystemActor, { code, name: `Sales Rep ${code.slice(2)}` });
      this.#reps.set(code, rep.id);
      if (plan !== null) {
        await this.#assign(code, plan, from);
      }
    }
  }

  async #plan(code: string, name: string, method: TierMethod, planTiers: Tiers): Promise<void> {
    const plan = await this.#services.plans.create(SystemActor, { code, name, method, tiers: tiers(planTiers) });
    this.#plans.set(code, plan.id);
  }

  async #assign(rep: string, plan: string, from: SalesPeriod): Promise<void> {
    await this.#services.reps.assignPlan(SystemActor, this.#id(this.#reps, rep), { planId: this.#id(this.#plans, plan), effectiveFrom: from.toString() });
  }

  async #deal(reference: string, description: string, amount: number, month: SalesPeriod, day: number, splits: [string, number][]): Promise<void> {
    const deal = await this.#services.deals.create(SystemActor, {
      reference,
      description,
      amount,
      closeDate: addDays(month.start, day - 1),
      splits: splits.map(([rep, sharePercent]) => ({ repId: this.#id(this.#reps, rep), sharePercent })),
    });
    this.#deals.set(reference, deal.id);
  }

  async #refund(deal: string, amount: number, refundDate: DateOnly, reason: string): Promise<void> {
    await this.#services.deals.refund(SystemActor, this.#id(this.#deals, deal), { amount, refundDate, reason });
  }

  #id(ids: ReadonlyMap<string, number>, key: string): number {
    const id = ids.get(key);
    if (id === undefined) {
      throw new Error(`${key} has not been added.`);
    }
    return id;
  }
}

function tiers(list: Tiers): { from: number; ratePercent: number }[] {
  return list.map(([from, ratePercent]) => ({ from, ratePercent }));
}
