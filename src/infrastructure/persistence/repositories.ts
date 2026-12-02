import { and, asc, desc, eq, gte, inArray, lt, lte, ne, or, sql, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  ClawbackFilter,
  ClawbackRepository,
  DealFilter,
  DealRepository,
  PeriodFilter,
  PeriodRepository,
  PlanFilter,
  PlanRepository,
  RepFilter,
  RepRepository,
  Repositories,
  StatementFilter,
  StatementRepository,
} from "../../application/repositories.js";
import type { Clawback } from "../../domain/clawbacks/clawback.js";
import type { DateOnly } from "../../domain/common/dates.js";
import type { Deal } from "../../domain/deals/deal.js";
import type { CommissionPeriod } from "../../domain/periods/commission-period.js";
import type { CommissionPlan } from "../../domain/plans/commission-plan.js";
import type { SalesRep } from "../../domain/reps/sales-rep.js";
import type { CommissionStatement } from "../../domain/statements/commission-statement.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  clawbackMapping,
  dealMapping,
  periodMapping,
  planMapping,
  repMapping,
  restoreClawback,
  restoreDeal,
  restorePeriod,
  restorePlan,
  restoreRep,
  restoreStatement,
  statementMapping,
} from "./mappings.js";
import { contains, countRows, groupBy, Repository } from "./repository.js";
import {
  clawbacks,
  commissionPeriods,
  commissionPlans,
  commissionStatements,
  dealSplits,
  deals,
  planAssignments,
  refunds,
  salesReps,
} from "./schema.js";
import type { RepositoryContext } from "./unit-of-work.js";

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

export class SqlitePlanRepository extends Repository<CommissionPlan> implements PlanRepository {
  protected readonly mapping = planMapping;

  get(id: number): CommissionPlan | undefined {
    const row = this.db.select().from(commissionPlans).where(eq(commissionPlans.id, id)).get();
    return row ? this.loaded(row.id, () => restorePlan(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, commissionPlans, eq(commissionPlans.code, code)) > 0;
  }

  list(filter: PlanFilter): Paged<CommissionPlan> {
    const condition = where([
      filter.search ? or(contains(commissionPlans.code, filter.search), contains(commissionPlans.name, filter.search)) : undefined,
      filter.status === undefined ? undefined : eq(commissionPlans.status, filter.status),
      filter.method === undefined ? undefined : eq(commissionPlans.method, filter.method),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(commissionPlans)
      .where(condition)
      .orderBy(asc(commissionPlans.status), asc(commissionPlans.code))
      .limit(size)
      .offset(offset)
      .all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restorePlan(row))),
      page,
      size,
      countRows(this.db, commissionPlans, condition),
    );
  }

  all(): Map<number, CommissionPlan> {
    const rows = this.db.select().from(commissionPlans).all();
    return new Map(rows.map((row) => [row.id, this.loaded(row.id, () => restorePlan(row))]));
  }
}

export class SqliteRepRepository extends Repository<SalesRep> implements RepRepository {
  protected readonly mapping = repMapping;

  get(id: number): SalesRep | undefined {
    return this.#restore(this.db.select().from(salesReps).where(eq(salesReps.id, id)).all())[0];
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, salesReps, eq(salesReps.code, code)) > 0;
  }

  list(filter: RepFilter): Paged<SalesRep> {
    const effective = sql`${planAssignments.salesRepId} = ${salesReps.id} AND ${planAssignments.effectiveFromStart} <= ${filter.monthStart}`;
    const condition = where([
      filter.search ? or(contains(salesReps.code, filter.search), contains(salesReps.name, filter.search)) : undefined,
      filter.isActive === undefined ? undefined : eq(salesReps.isActive, filter.isActive),
      filter.hasPlan === undefined ? undefined : sql`EXISTS (SELECT 1 FROM ${planAssignments} WHERE ${effective}) = ${filter.hasPlan ? 1 : 0}`,
      filter.planId === undefined
        ? undefined
        : sql`(SELECT ${planAssignments.planId} FROM ${planAssignments} WHERE ${effective} ORDER BY ${planAssignments.effectiveFromStart} DESC LIMIT 1) = ${filter.planId}`,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(salesReps).where(condition).orderBy(asc(salesReps.code)).limit(size).offset(offset).all();
    return paged(this.#restore(rows), page, size, countRows(this.db, salesReps, condition));
  }

  all(): SalesRep[] {
    return this.#restore(this.db.select().from(salesReps).orderBy(asc(salesReps.code)).all());
  }

  byIds(ids: Iterable<number>): Map<number, SalesRep> {
    const wanted = [...new Set(ids)];
    if (wanted.length === 0) {
      return new Map();
    }
    const reps = this.#restore(this.db.select().from(salesReps).where(inArray(salesReps.id, wanted)).all());
    return new Map(reps.map((r) => [r.id, r]));
  }

  #restore(rows: readonly (typeof salesReps.$inferSelect)[]): SalesRep[] {
    if (rows.length === 0) {
      return [];
    }
    const assignments = groupBy(
      this.db
        .select()
        .from(planAssignments)
        .where(
          inArray(
            planAssignments.salesRepId,
            rows.map((r) => r.id),
          ),
        )
        .all(),
      (a) => a.salesRepId,
    );
    return rows.map((row) => this.loaded(row.id, () => restoreRep(row, assignments.get(row.id) ?? [])));
  }
}

export class SqliteDealRepository extends Repository<Deal> implements DealRepository {
  protected readonly mapping = dealMapping;

  get(id: number): Deal | undefined {
    return this.#restore(this.db.select().from(deals).where(eq(deals.id, id)).all())[0];
  }

  referenceTaken(reference: string): boolean {
    return countRows(this.db, deals, eq(deals.reference, reference)) > 0;
  }

  list(filter: DealFilter): Paged<Deal> {
    const condition = where([
      filter.search ? or(contains(deals.reference, filter.search), contains(deals.description, filter.search)) : undefined,
      filter.repId === undefined
        ? undefined
        : inArray(deals.id, this.db.select({ id: dealSplits.dealId }).from(dealSplits).where(eq(dealSplits.repId, filter.repId))),
      filter.closedFrom === undefined ? undefined : gte(deals.closeDate, filter.closedFrom),
      filter.closedTo === undefined ? undefined : lte(deals.closeDate, filter.closedTo),
      filter.status === undefined ? undefined : eq(deals.status, filter.status),
      filter.hasRefunds === undefined
        ? undefined
        : sql`EXISTS (SELECT 1 FROM ${refunds} WHERE ${refunds.dealId} = ${deals.id}) = ${filter.hasRefunds ? 1 : 0}`,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(deals)
      .where(condition)
      .orderBy(desc(deals.closeDate), asc(deals.reference))
      .limit(size)
      .offset(offset)
      .all();
    return paged(this.#restore(rows), page, size, countRows(this.db, deals, condition));
  }

  bookedBetween(from: DateOnly, to: DateOnly): Deal[] {
    return this.#restore(
      this.db
        .select()
        .from(deals)
        .where(and(eq(deals.status, "Booked"), gte(deals.closeDate, from), lte(deals.closeDate, to)))
        .all(),
    );
  }

  #restore(rows: readonly (typeof deals.$inferSelect)[]): Deal[] {
    if (rows.length === 0) {
      return [];
    }
    const ids = rows.map((r) => r.id);
    const splits = groupBy(this.db.select().from(dealSplits).where(inArray(dealSplits.dealId, ids)).orderBy(asc(dealSplits.id)).all(), (s) => s.dealId);
    const dealRefunds = groupBy(this.db.select().from(refunds).where(inArray(refunds.dealId, ids)).orderBy(asc(refunds.id)).all(), (r) => r.dealId);
    return rows.map((row) => this.loaded(row.id, () => restoreDeal(row, splits.get(row.id) ?? [], dealRefunds.get(row.id) ?? [])));
  }
}

export class SqliteClawbackRepository extends Repository<Clawback> implements ClawbackRepository {
  protected readonly mapping = clawbackMapping;

  get(id: number): Clawback | undefined {
    const row = this.db.select().from(clawbacks).where(eq(clawbacks.id, id)).get();
    return row ? this.loaded(row.id, () => restoreClawback(row)) : undefined;
  }

  list(filter: ClawbackFilter): Paged<Clawback> {
    const condition = where([
      filter.repId === undefined ? undefined : eq(clawbacks.repId, filter.repId),
      filter.dealId === undefined ? undefined : eq(clawbacks.dealId, filter.dealId),
      filter.periodStart === undefined ? undefined : eq(clawbacks.periodStart, filter.periodStart),
      filter.originalPeriodStart === undefined ? undefined : eq(clawbacks.originalPeriodStart, filter.originalPeriodStart),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(clawbacks)
      .where(condition)
      .orderBy(desc(clawbacks.periodStart), asc(clawbacks.dealReference), asc(clawbacks.id))
      .limit(size)
      .offset(offset)
      .all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreClawback(row))),
      page,
      size,
      countRows(this.db, clawbacks, condition),
    );
  }

  inPeriod(periodStart: DateOnly): Clawback[] {
    const rows = this.db.select().from(clawbacks).where(eq(clawbacks.periodStart, periodStart)).all();
    return rows.map((row) => this.loaded(row.id, () => restoreClawback(row)));
  }

  periodStartsBetween(from: DateOnly, to: DateOnly): DateOnly[] {
    return this.db
      .select({ periodStart: clawbacks.periodStart })
      .from(clawbacks)
      .where(and(gte(clawbacks.periodStart, from), lte(clawbacks.periodStart, to)))
      .all()
      .map((r) => r.periodStart);
  }
}

export class SqlitePeriodRepository extends Repository<CommissionPeriod> implements PeriodRepository {
  protected readonly mapping = periodMapping;

  get(periodStart: DateOnly): CommissionPeriod | undefined {
    const row = this.db.select().from(commissionPeriods).where(eq(commissionPeriods.periodStart, periodStart)).get();
    return row ? this.loaded(row.id, () => restorePeriod(row)) : undefined;
  }

  list(filter: PeriodFilter): Paged<CommissionPeriod> {
    const condition = where([
      filter.status === undefined ? undefined : eq(commissionPeriods.status, filter.status),
      filter.year === undefined
        ? undefined
        : and(gte(commissionPeriods.periodStart, `${filter.year}-01-01`), lte(commissionPeriods.periodStart, `${filter.year}-12-01`)),
      filter.needsRerun === undefined ? undefined : eq(commissionPeriods.needsRerun, filter.needsRerun),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(commissionPeriods).where(condition).orderBy(desc(commissionPeriods.periodStart)).limit(size).offset(offset).all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restorePeriod(row))),
      page,
      size,
      countRows(this.db, commissionPeriods, condition),
    );
  }

  lastLockedStart(): DateOnly | undefined {
    return this.db
      .select({ start: commissionPeriods.periodStart })
      .from(commissionPeriods)
      .where(eq(commissionPeriods.status, "Locked"))
      .orderBy(desc(commissionPeriods.periodStart))
      .limit(1)
      .get()?.start;
  }

  firstUnlockedBefore(periodStart: DateOnly): DateOnly | undefined {
    return this.db
      .select({ start: commissionPeriods.periodStart })
      .from(commissionPeriods)
      .where(and(lt(commissionPeriods.periodStart, periodStart), ne(commissionPeriods.status, "Locked")))
      .orderBy(asc(commissionPeriods.periodStart))
      .limit(1)
      .get()?.start;
  }

  calculatedFrom(periodStart: DateOnly): CommissionPeriod[] {
    const rows = this.db
      .select()
      .from(commissionPeriods)
      .where(and(gte(commissionPeriods.periodStart, periodStart), eq(commissionPeriods.status, "Calculated")))
      .all();
    return rows.map((row) => this.loaded(row.id, () => restorePeriod(row)));
  }
}

export class SqliteStatementRepository extends Repository<CommissionStatement> implements StatementRepository {
  protected readonly mapping = statementMapping;

  get(id: number): CommissionStatement | undefined {
    const row = this.db.select().from(commissionStatements).where(eq(commissionStatements.id, id)).get();
    return row ? this.loaded(row.id, () => restoreStatement(row)) : undefined;
  }

  list(filter: StatementFilter): Paged<CommissionStatement> {
    const condition = where([
      filter.periodStart === undefined ? undefined : eq(commissionStatements.periodStart, filter.periodStart),
      filter.repId === undefined ? undefined : eq(commissionStatements.repId, filter.repId),
      filter.status === undefined ? undefined : eq(commissionStatements.status, filter.status),
      filter.planId === undefined ? undefined : eq(commissionStatements.planId, filter.planId),
      filter.hasClawbacks === undefined
        ? undefined
        : filter.hasClawbacks
          ? ne(commissionStatements.clawbackTotal, 0)
          : eq(commissionStatements.clawbackTotal, 0),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(commissionStatements)
      .where(condition)
      .orderBy(desc(commissionStatements.periodStart), asc(commissionStatements.repCode))
      .limit(size)
      .offset(offset)
      .all();
    return paged(
      rows.map((row) => this.loaded(row.id, () => restoreStatement(row))),
      page,
      size,
      countRows(this.db, commissionStatements, condition),
    );
  }

  ofPeriod(periodStart: DateOnly): CommissionStatement[] {
    const rows = this.db.select().from(commissionStatements).where(eq(commissionStatements.periodStart, periodStart)).all();
    return rows.map((row) => this.loaded(row.id, () => restoreStatement(row)));
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    plans: new SqlitePlanRepository(context),
    reps: new SqliteRepRepository(context),
    deals: new SqliteDealRepository(context),
    clawbacks: new SqliteClawbackRepository(context),
    periods: new SqlitePeriodRepository(context),
    statements: new SqliteStatementRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
