import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, type DomainEvent } from "../common/entity.js";
import { Money } from "../common/money.js";
import { SalesPeriod } from "../common/sales-period.js";
import type { Deal } from "../deals/deal.js";
import type { Refund } from "../deals/refund.js";
import type { ClawbackShare } from "./clawback-calculator.js";

export interface ClawbackCreated extends DomainEvent {
  readonly type: "ClawbackCreated";
  readonly clawbackId: number;
  readonly dealId: number;
  readonly repId: number;
  readonly period: string;
  readonly originalPeriod: string;
  readonly amount: number;
}

export interface ClawbackState {
  id: number;
  version: number;
  dealId: number;
  dealReference: string;
  refundId: number;
  repId: number;
  /** The first day of the month the clawback is deducted in: the month of the refund. */
  periodStart: DateOnly;
  originalPeriodStart: DateOnly;
  sharePercent: number;
  refundedCredit: number;
  ratePercent: number;
  amount: number;
  createdAt: Date;
}

/** Commission taken back in the month of a refund on a deal whose month was locked. */
export class Clawback extends AggregateRoot {
  readonly state: Readonly<ClawbackState>;

  private constructor(state: ClawbackState) {
    super(state.id, state.version);
    this.state = state;
  }

  static create(deal: Deal, refund: Refund, share: ClawbackShare, now: Date): Clawback {
    const period = SalesPeriod.of(refund.refundDate);
    if (!period.isAfter(deal.period)) {
      throw new Error("A clawback falls in a month after the deal's.");
    }
    const clawback = new Clawback({
      id: 0,
      version: 0,
      dealId: deal.id,
      dealReference: deal.reference,
      refundId: refund.id,
      repId: share.repId,
      periodStart: period.start,
      originalPeriodStart: deal.period.start,
      sharePercent: share.sharePercent,
      refundedCredit: share.refundedCredit,
      ratePercent: share.ratePercent,
      amount: Money.amount(share.amount, "The clawback"),
      createdAt: now,
    });
    clawback.raise(
      (): ClawbackCreated => ({
        type: "ClawbackCreated",
        occurredAt: now,
        clawbackId: clawback.id,
        dealId: clawback.dealId,
        repId: clawback.repId,
        period: clawback.period.toString(),
        originalPeriod: clawback.originalPeriod.toString(),
        amount: clawback.amount,
      }),
    );
    return clawback;
  }

  static restore(state: ClawbackState): Clawback {
    return new Clawback(state);
  }

  get dealId(): number {
    return this.state.dealId;
  }

  get dealReference(): string {
    return this.state.dealReference;
  }

  get repId(): number {
    return this.state.repId;
  }

  get amount(): number {
    return this.state.amount;
  }

  get period(): SalesPeriod {
    return SalesPeriod.of(this.state.periodStart);
  }

  get originalPeriod(): SalesPeriod {
    return SalesPeriod.of(this.state.originalPeriodStart);
  }
}
