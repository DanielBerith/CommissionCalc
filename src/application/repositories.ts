import type { Clawback } from "../domain/clawbacks/clawback.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { Deal, DealStatus } from "../domain/deals/deal.js";
import type { CommissionPeriod, PeriodStatus } from "../domain/periods/commission-period.js";
import type { CommissionPlan, PlanStatus } from "../domain/plans/commission-plan.js";
import type { TierMethod } from "../domain/plans/tier-calculator.js";
import type { SalesRep } from "../domain/reps/sales-rep.js";
import type { CommissionStatement, StatementStatus } from "../domain/statements/commission-statement.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface PlanFilter extends PageRequest {
  search?: string | undefined;
  status?: PlanStatus | undefined;
  method?: TierMethod | undefined;
}

export interface PlanRepository {
  get(id: number): CommissionPlan | undefined;
  codeTaken(code: string): boolean;
  list(filter: PlanFilter): Paged<CommissionPlan>;
  all(): Map<number, CommissionPlan>;
  add(plan: CommissionPlan): CommissionPlan;
}

/** planId and hasPlan go by the plan of the month that starts on <monthStart>. */
export interface RepFilter extends PageRequest {
  search?: string | undefined;
  isActive?: boolean | undefined;
  planId?: number | undefined;
  hasPlan?: boolean | undefined;
  monthStart: DateOnly;
}

export interface RepRepository {
  get(id: number): SalesRep | undefined;
  codeTaken(code: string): boolean;
  list(filter: RepFilter): Paged<SalesRep>;
  all(): SalesRep[];
  byIds(ids: Iterable<number>): Map<number, SalesRep>;
  add(rep: SalesRep): SalesRep;
}

export interface DealFilter extends PageRequest {
  search?: string | undefined;
  repId?: number | undefined;
  closedFrom?: DateOnly | undefined;
  closedTo?: DateOnly | undefined;
  status?: DealStatus | undefined;
  hasRefunds?: boolean | undefined;
}

export interface DealRepository {
  get(id: number): Deal | undefined;
  referenceTaken(reference: string): boolean;
  list(filter: DealFilter): Paged<Deal>;
  bookedBetween(from: DateOnly, to: DateOnly): Deal[];
  add(deal: Deal): Deal;
}

export interface ClawbackFilter extends PageRequest {
  repId?: number | undefined;
  dealId?: number | undefined;
  periodStart?: DateOnly | undefined;
  originalPeriodStart?: DateOnly | undefined;
}

export interface ClawbackRepository {
  get(id: number): Clawback | undefined;
  list(filter: ClawbackFilter): Paged<Clawback>;
  inPeriod(periodStart: DateOnly): Clawback[];
  periodStartsBetween(from: DateOnly, to: DateOnly): DateOnly[];
  add(clawback: Clawback): Clawback;
}

export interface PeriodFilter extends PageRequest {
  status?: PeriodStatus | undefined;
  year?: number | undefined;
  needsRerun?: boolean | undefined;
}

export interface PeriodRepository {
  get(periodStart: DateOnly): CommissionPeriod | undefined;
  list(filter: PeriodFilter): Paged<CommissionPeriod>;
  lastLockedStart(): DateOnly | undefined;
  firstUnlockedBefore(periodStart: DateOnly): DateOnly | undefined;
  calculatedFrom(periodStart: DateOnly): CommissionPeriod[];
  add(period: CommissionPeriod): CommissionPeriod;
}

export interface StatementFilter extends PageRequest {
  periodStart?: DateOnly | undefined;
  repId?: number | undefined;
  status?: StatementStatus | undefined;
  planId?: number | undefined;
  hasClawbacks?: boolean | undefined;
}

export interface StatementRepository {
  get(id: number): CommissionStatement | undefined;
  list(filter: StatementFilter): Paged<CommissionStatement>;
  ofPeriod(periodStart: DateOnly): CommissionStatement[];
  add(statement: CommissionStatement): CommissionStatement;
  remove(statement: CommissionStatement): void;
}

export interface Repositories extends AuditRepositories {
  plans: PlanRepository;
  reps: RepRepository;
  deals: DealRepository;
  clawbacks: ClawbackRepository;
  periods: PeriodRepository;
  statements: StatementRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number | string): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
