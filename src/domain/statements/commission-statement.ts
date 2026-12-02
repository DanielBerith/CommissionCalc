import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { SalesPeriod } from "../common/sales-period.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { RepCalculation, StatementClawbackLine, StatementDealLine } from "../calculation/commission-calculator.js";
import type { TierLine, TierMethod } from "../plans/tier-calculator.js";

/** Draft: made by a run of a month that is not locked, and replaced by the next run. Final: the month is locked. */
export const StatementStatuses = ["Draft", "Final"] as const;
export type StatementStatus = (typeof StatementStatuses)[number];

export interface StatementFigures {
  repCode: string;
  repName: string;
  planId: number | null;
  planCode: string | null;
  method: TierMethod | null;
  sales: number;
  commission: number;
  /** Commission as a percentage of sales; clawbacks for this month's deals use it. */
  effectiveRate: number;
  clawbackTotal: number;
  netPayable: number;
  deals: readonly StatementDealLine[];
  tiers: readonly TierLine[];
  clawbacks: readonly StatementClawbackLine[];
  summary: string;
  runNumber: number;
  calculatedAt: Date;
}

export interface StatementState extends StatementFigures {
  id: number;
  version: number;
  periodStart: DateOnly;
  repId: number;
  status: StatementStatus;
  finalizedAt: Date | null;
}

export class CommissionStatement extends AggregateRoot {
  static readonly SummaryMaxLength = 1000;
  static readonly Transitions = new StatusTransitions<StatementStatus>("Commission statement", StatementStatuses).allow("Draft", "Final");

  readonly state: Readonly<StatementState>;
  #state: StatementState;

  private constructor(state: StatementState) {
    super(state.id, state.version);
    this.#state = { ...state };
    this.state = this.#state;
  }

  static create(calculation: RepCalculation, period: SalesPeriod, runNumber: number, now: Date): CommissionStatement {
    return new CommissionStatement({
      id: 0,
      version: 0,
      periodStart: period.start,
      repId: calculation.rep.id,
      status: "Draft",
      finalizedAt: null,
      ...figures(calculation, runNumber, now),
    });
  }

  static restore(state: StatementState): CommissionStatement {
    return new CommissionStatement(state);
  }

  get period(): SalesPeriod {
    return SalesPeriod.of(this.#state.periodStart);
  }

  get repId(): number {
    return this.#state.repId;
  }

  get status(): StatementStatus {
    return this.#state.status;
  }

  recalculate(calculation: RepCalculation, runNumber: number, now: Date): void {
    this.ensureDraft();
    if (calculation.rep.id !== this.repId) {
      throw new Error("The calculation is for another rep.");
    }
    Object.assign(this.#state, figures(calculation, runNumber, now));
  }

  finalize(now: Date): void {
    CommissionStatement.Transitions.ensureCanTransition(this.status, "Final");
    this.#state.status = "Final";
    this.#state.finalizedAt = now;
  }

  ensureDraft(): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError("statement_final", `The ${this.period} statement of ${this.#state.repCode} is final.`);
    }
  }
}

function figures(calculation: RepCalculation, runNumber: number, now: Date): StatementFigures {
  const summary = calculation.summary;
  const max = CommissionStatement.SummaryMaxLength;
  return {
    repCode: calculation.rep.code,
    repName: calculation.rep.name,
    planId: calculation.plan?.id ?? null,
    planCode: calculation.plan?.code ?? null,
    method: calculation.plan?.method ?? null,
    sales: calculation.sales,
    commission: calculation.commission,
    effectiveRate: calculation.tiers.effectiveRate,
    clawbackTotal: calculation.clawbackTotal,
    netPayable: calculation.netPayable,
    deals: calculation.deals,
    tiers: calculation.tiers.lines,
    clawbacks: calculation.clawbacks,
    summary: summary.length > max ? `${summary.slice(0, max - 3)}...` : summary,
    runNumber,
    calculatedAt: now,
  };
}
