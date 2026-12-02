import { ActorMaxLength } from "../auditing/audit-entry.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { SalesPeriod } from "../common/sales-period.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { PeriodCalculated, PeriodLocked } from "./period-events.js";

/** Open: not run yet. Calculated: run at least once, and can be run again. Locked: final. */
export const PeriodStatuses = ["Open", "Calculated", "Locked"] as const;
export type PeriodStatus = (typeof PeriodStatuses)[number];

export interface PeriodState {
  id: number;
  version: number;
  periodStart: DateOnly;
  status: PeriodStatus;
  runCount: number;
  lastRunAt: Date | null;
  lastRunBy: string | null;
  needsRerun: boolean;
  totalCommission: number;
  totalClawbacks: number;
  statementCount: number;
  lockedBy: string | null;
  lockedAt: Date | null;
  createdAt: Date;
}

export interface RunTotals {
  statementCount: number;
  totalCommission: number;
  totalClawbacks: number;
}

/**
 * The commission run for one month. A run can be repeated as often as needed while deals settle; a change to a deal
 * or refund in a calculated month marks it as needing another run, and a month is only locked once its last run is
 * up to date, the month is over, and every earlier month with commission activity is locked.
 */
export class CommissionPeriod extends AggregateRoot {
  static readonly Transitions = new StatusTransitions<PeriodStatus>("Commission period", PeriodStatuses)
    .allow("Open", "Calculated")
    .allow("Calculated", "Calculated", "Locked");

  readonly state: Readonly<PeriodState>;
  #state: PeriodState;

  private constructor(state: PeriodState) {
    super(state.id, state.version);
    this.#state = { ...state };
    this.state = this.#state;
  }

  static create(period: SalesPeriod, now: Date): CommissionPeriod {
    return new CommissionPeriod({
      id: 0,
      version: 0,
      periodStart: period.start,
      status: "Open",
      runCount: 0,
      lastRunAt: null,
      lastRunBy: null,
      needsRerun: false,
      totalCommission: 0,
      totalClawbacks: 0,
      statementCount: 0,
      lockedBy: null,
      lockedAt: null,
      createdAt: now,
    });
  }

  static restore(state: PeriodState): CommissionPeriod {
    return new CommissionPeriod(state);
  }

  /** Months are locked in order, so every month up to <lastLocked> is closed to changes. */
  static ensureOpen(period: SalesPeriod, lastLocked: SalesPeriod | null): void {
    if (lastLocked && !period.isAfter(lastLocked)) {
      throw new BusinessRuleError(
        "period_locked",
        period.equals(lastLocked)
          ? `Period ${period} is locked; deals, refunds and plans in it can no longer change.`
          : `Period ${period} comes before the locked period ${lastLocked}; deals, refunds and plans in it can no longer change.`,
      );
    }
  }

  get period(): SalesPeriod {
    return SalesPeriod.of(this.#state.periodStart);
  }

  get status(): PeriodStatus {
    return this.#state.status;
  }

  get runCount(): number {
    return this.#state.runCount;
  }

  get needsRerun(): boolean {
    return this.#state.needsRerun;
  }

  get isLocked(): boolean {
    return this.status === "Locked";
  }

  get allowedTransitions(): PeriodStatus[] {
    return CommissionPeriod.Transitions.allowedFrom(this.status);
  }

  ensureCanRun(today: DateOnly): void {
    CommissionPeriod.Transitions.ensureCanTransition(this.status, "Calculated");
    if (this.period.start > today) {
      throw new BusinessRuleError("period_not_started", `Period ${this.period} has not started yet.`);
    }
  }

  recordRun(totals: RunTotals, today: DateOnly, runBy: string, now: Date): void {
    this.ensureCanRun(today);
    const state = this.#state;
    state.status = "Calculated";
    state.runCount += 1;
    state.needsRerun = false;
    state.statementCount = totals.statementCount;
    state.totalCommission = totals.totalCommission;
    state.totalClawbacks = totals.totalClawbacks;
    state.lastRunBy = Guard.text(runBy, "Run by", ActorMaxLength);
    state.lastRunAt = now;
    const runNumber = state.runCount;
    this.raise(
      (): PeriodCalculated => ({
        type: "PeriodCalculated",
        occurredAt: now,
        periodId: this.id,
        period: this.period.toString(),
        runNumber,
        ...totals,
        calculatedBy: runBy,
      }),
    );
  }

  markChanged(): void {
    this.ensureOpenForChanges();
    if (this.status === "Calculated") {
      this.#state.needsRerun = true;
    }
  }

  ensureOpenForChanges(): void {
    if (this.isLocked) {
      throw new BusinessRuleError("period_locked", `Period ${this.period} is locked; deals, refunds and plans in it can no longer change.`);
    }
  }

  /** Makes the month final. <earlierUnlocked> is the earliest earlier month that is not locked yet, if any. */
  lock(today: DateOnly, earlierUnlocked: SalesPeriod | null, lockedBy: string, now: Date): void {
    CommissionPeriod.Transitions.ensureCanTransition(this.status, "Locked");
    const period = this.period;
    if (period.end >= today) {
      throw new BusinessRuleError("period_not_ended", `Period ${period} runs until ${period.end} and can only be locked after it ends.`);
    }
    if (this.needsRerun) {
      throw new BusinessRuleError("period_needs_rerun", `Period ${period} changed after its last run; run it again before locking.`);
    }
    if (earlierUnlocked) {
      throw new BusinessRuleError("earlier_period_unlocked", `Period ${earlierUnlocked} has commission activity and must be locked before ${period}.`);
    }
    const state = this.#state;
    state.status = "Locked";
    state.lockedBy = Guard.text(lockedBy, "Locked by", ActorMaxLength);
    state.lockedAt = now;
    this.raise(
      (): PeriodLocked => ({
        type: "PeriodLocked",
        occurredAt: now,
        periodId: this.id,
        period: period.toString(),
        totalCommission: state.totalCommission,
        totalClawbacks: state.totalClawbacks,
        lockedBy,
      }),
    );
  }
}
