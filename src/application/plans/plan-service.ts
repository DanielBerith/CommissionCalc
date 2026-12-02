import { z } from "zod";
import { dateOf } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import { SalesPeriod } from "../../domain/common/sales-period.js";
import { EntityNames } from "../../domain/entity-names.js";
import { CommissionPlan, PlanStatuses, type PlanStatus } from "../../domain/plans/commission-plan.js";
import { CommissionTiers, type CommissionTier } from "../../domain/plans/commission-tier.js";
import { TierCalculator, TierMethods, type TierLine, type TierMethod } from "../../domain/plans/tier-calculator.js";
import { percentage } from "../common/amounts.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, list, number, object, oneOf, optionalText, pagingShape, parse, query, text } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

const tiers = list(
  object({ from: number({ min: 0, minInclusive: true, max: Money.MaxAmount, decimals: Money.Decimals }), ratePercent: percentage(true) }),
  { min: 1, max: CommissionTiers.MaxTiers, minMessage: "Required." },
);
export const createPlanRequest = object({ code: code(CommissionPlan.CodeMaxLength), name: text(CommissionPlan.NameMaxLength), method: oneOf(TierMethods), tiers });
export const updatePlanRequest = object({ name: text(CommissionPlan.NameMaxLength), method: oneOf(TierMethods), tiers });
export const copyPlanRequest = object({ code: code(CommissionPlan.CodeMaxLength), name: optionalText(CommissionPlan.NameMaxLength) });
export const planQuery = z.object({ search: query.text(), status: query.oneOf(PlanStatuses), method: query.oneOf(TierMethods), ...pagingShape });
export const planCalculationQuery = z.object({
  sales: query.requiredNumber({ min: 0, minInclusive: true, max: Money.MaxAmount, decimals: Money.Decimals }),
});

export interface TierDto {
  from: number;
  to: number | null;
  ratePercent: number;
}

export interface PlanDto {
  id: number;
  code: string;
  name: string;
  method: TierMethod;
  tiers: TierDto[];
  description: string;
  status: PlanStatus;
  allowedTransitions: PlanStatus[];
  repsOnPlan: number;
  createdAt: Date;
  activatedAt: Date | null;
  retiredAt: Date | null;
}

export interface PlanCalculationDto {
  planId: number;
  planCode: string;
  method: TierMethod;
  sales: number;
  commission: number;
  effectiveRate: number;
  lines: TierLine[];
}

/** An active plan cannot change, so a statement always matches the plan it names. */
export class PlanService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<PlanDto> {
    const filter = parse(planQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.plans.list(filter);
      const counts = repCounts(tx);
      return { ...page, items: page.items.map((p) => toPlanDto(p, counts.get(p.id) ?? 0)) };
    });
  }

  get(id: number): PlanDto {
    return this.#uow.read((tx) => dto(tx, found(tx.plans.get(id), EntityNames.plan, id)));
  }

  create(actor: string, input: unknown): Promise<PlanDto> {
    const request = parse(createPlanRequest, input);
    return this.#uow.write(actor, (tx) => {
      const plan = CommissionPlan.create(request.code, request.name, request.method, request.tiers, tx.now);
      return toPlanDto(add(tx, plan), 0);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<PlanDto> {
    const request = parse(updatePlanRequest, input);
    return this.#change(actor, id, (plan) => plan.update(request.name, request.method, request.tiers));
  }

  activate(actor: string, id: number): Promise<PlanDto> {
    return this.#change(actor, id, (plan, now) => plan.activate(now));
  }

  retire(actor: string, id: number): Promise<PlanDto> {
    return this.#change(actor, id, (plan, now) => plan.retire(now));
  }

  copy(actor: string, id: number, input: unknown): Promise<PlanDto> {
    const request = parse(copyPlanRequest, input);
    return this.#uow.write(actor, (tx) => {
      const source = found(tx.plans.get(id), EntityNames.plan, id);
      const plan = CommissionPlan.create(request.code, request.name ?? source.name, source.method, source.tiers, tx.now);
      return toPlanDto(add(tx, plan), 0);
    });
  }

  calculate(id: number, input: unknown): PlanCalculationDto {
    const { sales } = parse(planCalculationQuery, input);
    return this.#uow.read((tx) => {
      const plan = found(tx.plans.get(id), EntityNames.plan, id);
      const result = TierCalculator.calculate(sales, plan.method, plan.tiers);
      return {
        planId: plan.id,
        planCode: plan.code,
        method: plan.method,
        sales: result.sales,
        commission: result.commission,
        effectiveRate: result.effectiveRate,
        lines: [...result.lines],
      };
    });
  }

  #change(actor: string, id: number, change: (plan: CommissionPlan, now: Date) => void): Promise<PlanDto> {
    return this.#uow.write(actor, (tx) => {
      const plan = found(tx.plans.get(id), EntityNames.plan, id);
      change(plan, tx.now);
      tx.save();
      return dto(tx, plan);
    });
  }
}

export function tierDtos(tiers: readonly CommissionTier[]): TierDto[] {
  return tiers.map((t, i) => ({ from: t.from, to: CommissionTiers.upTo(tiers, i), ratePercent: t.ratePercent }));
}

function add(tx: Transaction<Repositories>, plan: CommissionPlan): CommissionPlan {
  if (tx.plans.codeTaken(plan.code)) {
    throw new ConflictError(`Plan code ${plan.code} is already in use.`);
  }
  tx.plans.add(plan);
  tx.save();
  return plan;
}

function repCounts(tx: Transaction<Repositories>): Map<number, number> {
  const current = SalesPeriod.of(dateOf(tx.now));
  const counts = new Map<number, number>();
  for (const rep of tx.reps.all()) {
    const planId = rep.planFor(current);
    if (planId !== null) {
      counts.set(planId, (counts.get(planId) ?? 0) + 1);
    }
  }
  return counts;
}

function dto(tx: Transaction<Repositories>, plan: CommissionPlan): PlanDto {
  return toPlanDto(plan, repCounts(tx).get(plan.id) ?? 0);
}

function toPlanDto(plan: CommissionPlan, repsOnPlan: number): PlanDto {
  return {
    id: plan.id,
    code: plan.code,
    name: plan.name,
    method: plan.method,
    tiers: tierDtos(plan.tiers),
    description: plan.describe(),
    status: plan.status,
    allowedTransitions: plan.allowedTransitions,
    repsOnPlan,
    createdAt: plan.createdAt,
    activatedAt: plan.activatedAt,
    retiredAt: plan.retiredAt,
  };
}
