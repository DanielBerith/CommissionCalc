import { z } from "zod";
import { CommissionCalculator } from "../../domain/calculation/commission-calculator.js";
import { dateOf } from "../../domain/common/dates.js";
import { round, sum } from "../../domain/common/numbers.js";
import { SalesPeriod } from "../../domain/common/sales-period.js";
import { EntityNames } from "../../domain/entity-names.js";
import { CommissionPeriod, PeriodStatuses, type PeriodStatus } from "../../domain/periods/commission-period.js";
import { CommissionStatement } from "../../domain/statements/commission-statement.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { pagingShape, parse, parseMonth, query } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import { toStatementSummary, type StatementSummaryDto } from "../statements/statement-service.js";
import { lastLocked } from "./period-records.js";

type Tx = Transaction<Repositories>;

export const periodQuery = z.object({
  status: query.oneOf(PeriodStatuses),
  year: query.integer(SalesPeriod.FirstYear, SalesPeriod.LastYear),
  needsRerun: query.boolean(),
  ...pagingShape,
});

export interface PeriodDto {
  period: string;
  status: PeriodStatus;
  allowedTransitions: PeriodStatus[];
  needsRerun: boolean;
  runCount: number;
  lastRunAt: Date | null;
  lastRunBy: string | null;
  statementCount: number;
  totalCommission: number;
  totalClawbacks: number;
  totalNetPayable: number;
  dealCount: number;
  dealAmount: number;
  clawbackCount: number;
  lockedBy: string | null;
  lockedAt: Date | null;
  createdAt: Date;
}

export interface PeriodRunDto {
  period: PeriodDto;
  statementsCreated: number;
  statementsRecalculated: number;
  statementsRemoved: number;
  statements: StatementSummaryDto[];
}

interface Activity {
  dealCount: number;
  dealAmount: number;
  clawbackCount: number;
}

/** Runs and locks hold the write lock, so no deal or refund can change the month between reading and saving its figures. */
export class PeriodService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<PeriodDto> {
    const filter = parse(periodQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.periods.list(filter);
      const activity = activityOf(
        tx,
        page.items.map((p) => p.period),
      );
      return { ...page, items: page.items.map((p) => toDto(p, activity.get(p.period.start))) };
    });
  }

  get(period: string): PeriodDto {
    const month = parseMonth(period, "period");
    return this.#uow.read((tx) => dto(tx, found(tx.periods.get(month.start), EntityNames.period, month.toString())));
  }

  /** New reps get a statement, others have theirs recalculated, and reps no longer in the month lose theirs. */
  run(actor: string, period: string): Promise<PeriodRunDto> {
    const month = parseMonth(period, "period");
    return this.#uow.write(actor, (tx) => {
      const today = dateOf(tx.now);
      let record = tx.periods.get(month.start);
      if (!record) {
        CommissionPeriod.ensureOpen(month, lastLocked(tx));
        record = tx.periods.add(CommissionPeriod.create(month, tx.now));
      }
      record.ensureCanRun(today);
      const calculation = CommissionCalculator.calculate(
        month,
        tx.reps.all(),
        tx.plans.all(),
        tx.deals.bookedBetween(month.start, month.end),
        tx.clawbacks.inPeriod(month.start),
      );
      record.recordRun(
        { statementCount: calculation.reps.length, totalCommission: calculation.totalCommission, totalClawbacks: calculation.totalClawbacks },
        today,
        tx.actor,
        tx.now,
      );
      const existing = new Map(tx.statements.ofPeriod(month.start).map((s) => [s.repId, s]));
      let created = 0;
      const statements = calculation.reps.map((rep) => {
        const statement = existing.get(rep.rep.id);
        if (statement) {
          existing.delete(rep.rep.id);
          statement.recalculate(rep, record.runCount, tx.now);
          return statement;
        }
        created += 1;
        return tx.statements.add(CommissionStatement.create(rep, month, record.runCount, tx.now));
      });
      for (const stale of existing.values()) {
        stale.ensureDraft();
        tx.statements.remove(stale);
      }
      tx.save();
      return {
        period: dto(tx, record),
        statementsCreated: created,
        statementsRecalculated: statements.length - created,
        statementsRemoved: existing.size,
        statements: statements.map(toStatementSummary).sort((a, b) => (a.repCode < b.repCode ? -1 : a.repCode > b.repCode ? 1 : 0)),
      };
    });
  }

  lock(actor: string, period: string): Promise<PeriodDto> {
    const month = parseMonth(period, "period");
    return this.#uow.write(actor, (tx) => {
      const record = found(tx.periods.get(month.start), EntityNames.period, month.toString());
      const earlier = tx.periods.firstUnlockedBefore(month.start);
      record.lock(dateOf(tx.now), earlier === undefined ? null : SalesPeriod.of(earlier), tx.actor, tx.now);
      for (const statement of tx.statements.ofPeriod(month.start)) {
        statement.finalize(tx.now);
      }
      tx.save();
      return dto(tx, record);
    });
  }
}

/** The booked deals and clawbacks in each month, counted now rather than at the last run. */
function activityOf(tx: Tx, months: readonly SalesPeriod[]): Map<string, Activity> {
  const result = new Map<string, Activity>();
  if (months.length === 0) {
    return result;
  }
  const sorted = [...months].sort((a, b) => a.compare(b));
  const from = sorted[0]!.start;
  const to = sorted[sorted.length - 1]!.end;
  const deals = tx.deals.bookedBetween(from, to);
  const clawbacks = tx.clawbacks.periodStartsBetween(from, to);
  for (const month of months) {
    const inMonth = deals.filter((d) => month.contains(d.closeDate));
    result.set(month.start, {
      dealCount: inMonth.length,
      dealAmount: sum(inMonth.map((d) => d.amount)),
      clawbackCount: clawbacks.filter((start) => start === month.start).length,
    });
  }
  return result;
}

function dto(tx: Tx, record: CommissionPeriod): PeriodDto {
  return toDto(record, activityOf(tx, [record.period]).get(record.period.start));
}

function toDto(record: CommissionPeriod, activity: Activity | undefined): PeriodDto {
  const s = record.state;
  return {
    period: record.period.toString(),
    status: s.status,
    allowedTransitions: record.allowedTransitions,
    needsRerun: s.needsRerun,
    runCount: s.runCount,
    lastRunAt: s.lastRunAt,
    lastRunBy: s.lastRunBy,
    statementCount: s.statementCount,
    totalCommission: s.totalCommission,
    totalClawbacks: s.totalClawbacks,
    totalNetPayable: round(s.totalCommission - s.totalClawbacks),
    dealCount: activity?.dealCount ?? 0,
    dealAmount: activity?.dealAmount ?? 0,
    clawbackCount: activity?.clawbackCount ?? 0,
    lockedBy: s.lockedBy,
    lockedAt: s.lockedAt,
    createdAt: s.createdAt,
  };
}
