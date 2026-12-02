import type { DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";
import { round, sum } from "../common/numbers.js";
import type { SalesPeriod } from "../common/sales-period.js";
import type { Clawback } from "../clawbacks/clawback.js";
import type { Deal } from "../deals/deal.js";
import type { CommissionPlan } from "../plans/commission-plan.js";
import { TierCalculator, TierResult } from "../plans/tier-calculator.js";
import type { SalesRep } from "../reps/sales-rep.js";

export interface StatementDealLine {
  readonly dealId: number;
  readonly reference: string;
  readonly closeDate: DateOnly;
  readonly dealAmount: number;
  readonly commissionableAmount: number;
  readonly sharePercent: number;
  readonly credited: number;
}

export interface StatementClawbackLine {
  readonly clawbackId: number;
  readonly dealId: number;
  readonly dealReference: string;
  readonly originalPeriod: string;
  readonly refundedCredit: number;
  readonly ratePercent: number;
  readonly amount: number;
}

/** One rep's figures for a month. A rep without a plan earns nothing but still has clawbacks deducted. */
export class RepCalculation {
  readonly rep: SalesRep;
  readonly plan: CommissionPlan | null;
  readonly deals: readonly StatementDealLine[];
  readonly tiers: TierResult;
  readonly clawbacks: readonly StatementClawbackLine[];

  constructor(rep: SalesRep, plan: CommissionPlan | null, deals: readonly StatementDealLine[], tiers: TierResult, clawbacks: readonly StatementClawbackLine[]) {
    this.rep = rep;
    this.plan = plan;
    this.deals = deals;
    this.tiers = tiers;
    this.clawbacks = clawbacks;
  }

  get sales(): number {
    return this.tiers.sales;
  }

  get commission(): number {
    return this.tiers.commission;
  }

  get clawbackTotal(): number {
    return sum(this.clawbacks.map((c) => c.amount));
  }

  /** Commission less clawbacks; negative when the rep gives back more than they earned this month. */
  get netPayable(): number {
    return round(this.commission - this.clawbackTotal);
  }

  get summary(): string {
    return StatementText.summarize(this);
  }
}

export class PeriodCalculation {
  readonly period: SalesPeriod;
  readonly reps: readonly RepCalculation[];

  constructor(period: SalesPeriod, reps: readonly RepCalculation[]) {
    this.period = period;
    this.reps = reps;
  }

  get totalCommission(): number {
    return sum(this.reps.map((r) => r.commission));
  }

  get totalClawbacks(): number {
    return sum(this.reps.map((r) => r.clawbackTotal));
  }
}

/**
 * Works out a month's commission for every rep. A rep gets a statement when they are credited with a deal closed in
 * the month, have a clawback in it, or are active with a plan for it.
 */
export const CommissionCalculator = {
  calculate(
    period: SalesPeriod,
    reps: readonly SalesRep[],
    plans: ReadonlyMap<number, CommissionPlan>,
    deals: readonly Deal[],
    clawbacks: readonly Clawback[],
  ): PeriodCalculation {
    const dealLines = new Map<number, StatementDealLine[]>();
    deals
      .filter((d) => d.status === "Booked" && d.period.equals(period))
      .sort((a, b) => compare(a.closeDate, b.closeDate) || compare(a.reference, b.reference))
      .forEach((d) => {
        for (const credit of d.credits()) {
          push(dealLines, credit.repId, {
            dealId: d.id,
            reference: d.reference,
            closeDate: d.closeDate,
            dealAmount: d.amount,
            commissionableAmount: d.commissionableAmount,
            sharePercent: credit.sharePercent,
            credited: credit.credited,
          });
        }
      });
    const clawbackLines = new Map<number, StatementClawbackLine[]>();
    clawbacks
      .filter((c) => c.period.equals(period))
      .sort((a, b) => compare(a.state.originalPeriodStart, b.state.originalPeriodStart) || compare(a.dealReference, b.dealReference))
      .forEach((c) =>
        push(clawbackLines, c.repId, {
          clawbackId: c.id,
          dealId: c.dealId,
          dealReference: c.dealReference,
          originalPeriod: c.originalPeriod.toString(),
          refundedCredit: c.state.refundedCredit,
          ratePercent: c.state.ratePercent,
          amount: c.amount,
        }),
      );

    const included = reps
      .filter((r) => dealLines.has(r.id) || clawbackLines.has(r.id) || (r.isActive && r.planFor(period) !== null))
      .sort((a, b) => compare(a.code, b.code));
    const withoutPlan = included.filter((r) => dealLines.has(r.id) && r.planFor(period) === null).map((r) => r.code);
    if (withoutPlan.length > 0) {
      throw new BusinessRuleError(
        "rep_without_plan",
        `${withoutPlan.join(", ")} ${withoutPlan.length === 1 ? "has" : "have"} deals in ${period} but no commission plan for it; assign a plan first.`,
      );
    }
    return new PeriodCalculation(
      period,
      included.map((rep) => {
        const planId = rep.planFor(period);
        const plan = planId === null ? null : plans.get(planId);
        if (plan === undefined) {
          throw new Error(`Plan ${planId} was not loaded.`);
        }
        const lines = dealLines.get(rep.id) ?? [];
        const sales = sum(lines.map((l) => l.credited));
        const tiers = plan === null ? new TierResult(sales, 0, []) : TierCalculator.calculate(sales, plan.method, plan.tiers);
        return new RepCalculation(rep, plan, lines, tiers, clawbackLines.get(rep.id) ?? []);
      }),
    );
  },
};

export const StatementText = {
  summarize(calculation: RepCalculation): string {
    const count = calculation.deals.length;
    const parts = [`Sales ${Money.format(calculation.sales)} from ${count} ${count === 1 ? "deal" : "deals"}`];
    const plan = calculation.plan;
    if (plan) {
      const earned = calculation.tiers.lines.filter((l) => l.amount > 0).map((l) => `${Money.percent(l.ratePercent)} on ${Money.format(l.amount)}`);
      parts.push(
        earned.length === 0
          ? `plan ${plan.code} (${plan.method}): no commission`
          : `plan ${plan.code} (${plan.method}): ${earned.join(" + ")} = ${Money.format(calculation.commission)}`,
      );
    } else {
      parts.push("no commission plan this month");
    }
    if (calculation.clawbacks.length > 0) {
      const deals = [...new Set(calculation.clawbacks.map((c) => c.dealReference))];
      parts.push(`less clawbacks of ${Money.format(calculation.clawbackTotal)} for ${deals.join(", ")}`);
    }
    parts.push(`net ${Money.format(calculation.netPayable)}`);
    return `${parts.join("; ")}.`;
  },
};

function push<K, V>(map: Map<K, V[]>, key: K, value: V): void {
  const list = map.get(key);
  if (list) {
    list.push(value);
  } else {
    map.set(key, [value]);
  }
}

function compare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}
