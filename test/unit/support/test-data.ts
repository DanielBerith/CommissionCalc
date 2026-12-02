import { expect } from "vitest";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { BusinessRuleError, DomainError } from "../../../src/domain/common/errors.js";
import { SalesPeriod } from "../../../src/domain/common/sales-period.js";
import { Deal, type DealDetails } from "../../../src/domain/deals/deal.js";
import { CommissionPlan } from "../../../src/domain/plans/commission-plan.js";
import type { CommissionTier } from "../../../src/domain/plans/commission-tier.js";
import type { TierMethod } from "../../../src/domain/plans/tier-calculator.js";
import { SalesRep } from "../../../src/domain/reps/sales-rep.js";

/** Monday 16 March 2026, 09:00 UTC. */
export const Today: DateOnly = "2026-03-16";
export const Now = new Date("2026-03-16T09:00:00Z");
export const March = new SalesPeriod(2026, 3);
export const February = new SalesPeriod(2026, 2);
export const January = new SalesPeriod(2026, 1);

export type TierList = [from: number, ratePercent: number][];

export function tiers(...list: TierList): CommissionTier[] {
  return list.map(([from, ratePercent]) => ({ from, ratePercent }));
}

export function draftPlan(id: number, code: string, method: TierMethod, ...list: TierList): CommissionPlan {
  const plan = CommissionPlan.create(code, `Plan ${code}`, method, tiers(...list), Now);
  plan.assignId(id);
  return plan;
}

export function activePlan(id: number, code: string, method: TierMethod, ...list: TierList): CommissionPlan {
  const plan = draftPlan(id, code, method, ...list);
  plan.activate(Now);
  return plan;
}

/** Marginal: 3% to 20,000, 5% to 50,000, 8% above. */
export function standard(id = 1): CommissionPlan {
  return activePlan(id, "STD", "Marginal", [0, 3], [20_000, 5], [50_000, 8]);
}

/** Retroactive: 4% below 30,000, 6% below 60,000, 9% from 60,000. */
export function senior(id = 2): CommissionPlan {
  return activePlan(id, "SENIOR", "Retroactive", [0, 4], [30_000, 6], [60_000, 9]);
}

export function rep(id: number, plan?: CommissionPlan, from: SalesPeriod = January): SalesRep {
  const number = String(id).padStart(3, "0");
  const created = SalesRep.create(`R-${number}`, `Sales Rep ${number}`, Now);
  created.assignId(id);
  if (plan) {
    created.assignPlan(plan, from, null, "user1", Now);
  }
  return created;
}

export function reps(...list: SalesRep[]): Map<number, SalesRep> {
  return new Map(list.map((r) => [r.id, r]));
}

export type Shares = [rep: SalesRep, sharePercent: number][];

export function details(amount: number, closeDate: DateOnly, ...shares: Shares): DealDetails {
  return { description: "Deal", amount, closeDate, splits: shares.map(([r, sharePercent]) => ({ repId: r.id, sharePercent })) };
}

export function deal(id: number, amount: number, closeDate: DateOnly, ...shares: Shares): Deal {
  const created = Deal.create(
    `D-${id}`,
    details(amount, closeDate, ...shares),
    reps(...shares.map(([r]) => r)),
    Today,
    Now,
  );
  created.assignId(id);
  return created;
}

export function day(period: SalesPeriod, dayOfMonth: number): DateOnly {
  return addDays(period.start, dayOfMonth - 1);
}

export function codeOf(action: () => unknown): string {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(DomainError);
    return (error as DomainError).code;
  }
  throw new Error("Expected a domain error.");
}

export function ruleError(action: () => unknown): BusinessRuleError {
  try {
    action();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return error as BusinessRuleError;
  }
  throw new Error("Expected a business rule error.");
}
