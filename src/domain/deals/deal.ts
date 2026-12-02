import { ActorMaxLength } from "../auditing/audit-entry.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { round, sum } from "../common/numbers.js";
import { SalesPeriod } from "../common/sales-period.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { SalesRep } from "../reps/sales-rep.js";
import { DealSplit, DealSplits, type SplitShare } from "./deal-splits.js";
import { Refund } from "./refund.js";

export const DealStatuses = ["Booked", "Voided"] as const;
export type DealStatus = (typeof DealStatuses)[number];

export interface DealDetails {
  readonly description: string;
  readonly amount: number;
  readonly closeDate: DateOnly;
  readonly splits: readonly SplitShare[];
}

export interface DealState {
  id: number;
  version: number;
  reference: string;
  description: string;
  amount: number;
  closeDate: DateOnly;
  status: DealStatus;
  createdAt: Date;
  voidedBy: string | null;
  voidedAt: Date | null;
  voidReason: string | null;
}

export interface Credit {
  readonly repId: number;
  readonly sharePercent: number;
  readonly credited: number;
}

/**
 * A won deal. Commission is paid in the month it closed, to the reps it is split between. Its own month must not be
 * locked for it to be booked, changed or voided.
 */
export class Deal extends AggregateRoot {
  static readonly ReferenceMaxLength = 30;
  static readonly DescriptionMaxLength = 200;
  static readonly ReasonMaxLength = 300;
  static readonly Transitions = new StatusTransitions<DealStatus>("Deal", DealStatuses).allow("Booked", "Voided");

  readonly reference: string;
  readonly createdAt: Date;
  #state: DealState;
  #splits: DealSplit[];
  #refunds: Refund[];

  private constructor(state: DealState, splits: DealSplit[], refunds: Refund[]) {
    super(state.id, state.version);
    this.reference = state.reference;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
    this.#splits = splits;
    this.#refunds = refunds;
  }

  static create(reference: string, details: DealDetails, reps: ReadonlyMap<number, SalesRep>, today: DateOnly, now: Date): Deal {
    const deal = new Deal(
      {
        id: 0,
        version: 0,
        reference: Guard.code(reference, "Reference", Deal.ReferenceMaxLength),
        description: "",
        amount: 0,
        closeDate: today,
        status: "Booked",
        createdAt: now,
        voidedBy: null,
        voidedAt: null,
        voidReason: null,
      },
      [],
      [],
    );
    deal.#apply(details, reps, today);
    return deal;
  }

  static restore(state: DealState, splits: DealSplit[], refunds: Refund[]): Deal {
    return new Deal(state, splits, refunds);
  }

  get description(): string {
    return this.#state.description;
  }

  get amount(): number {
    return this.#state.amount;
  }

  get closeDate(): DateOnly {
    return this.#state.closeDate;
  }

  get status(): DealStatus {
    return this.#state.status;
  }

  get voidedBy(): string | null {
    return this.#state.voidedBy;
  }

  get voidedAt(): Date | null {
    return this.#state.voidedAt;
  }

  get voidReason(): string | null {
    return this.#state.voidReason;
  }

  get splits(): readonly DealSplit[] {
    return this.#splits;
  }

  get refunds(): readonly Refund[] {
    return this.#refunds;
  }

  get period(): SalesPeriod {
    return SalesPeriod.of(this.closeDate);
  }

  get refundedAmount(): number {
    return sum(this.#refunds.map((r) => r.amount));
  }

  get remainingAmount(): number {
    return round(this.amount - this.refundedAmount);
  }

  /** The amount commission is paid on in the deal's own month: less refunds recorded before it was locked. */
  get commissionableAmount(): number {
    return round(this.amount - sum(this.#refunds.filter((r) => !r.createsClawback).map((r) => r.amount)));
  }

  get allowedTransitions(): DealStatus[] {
    return Deal.Transitions.allowedFrom(this.status);
  }

  credits(): Credit[] {
    const parts = DealSplits.divide(
      this.commissionableAmount,
      this.#splits.map((s) => s.sharePercent),
    );
    return this.#splits.map((s, i) => ({ repId: s.repId, sharePercent: s.sharePercent, credited: parts[i] ?? 0 }));
  }

  change(details: DealDetails, reps: ReadonlyMap<number, SalesRep>, today: DateOnly): void {
    this.#ensureBooked();
    if (this.#refunds.length > 0) {
      throw new BusinessRuleError("deal_has_refunds", `Deal ${this.reference} has refunds and can no longer be changed.`);
    }
    this.#apply(details, reps, today);
  }

  void(voidedBy: string, reason: string | null, now: Date): void {
    Deal.Transitions.ensureCanTransition(this.status, "Voided");
    if (this.#refunds.length > 0) {
      throw new BusinessRuleError("deal_has_refunds", `Deal ${this.reference} has refunds and cannot be voided.`);
    }
    this.#state.status = "Voided";
    this.#state.voidedBy = Guard.text(voidedBy, "Voided by", ActorMaxLength);
    this.#state.voidedAt = now;
    this.#state.voidReason = Guard.optionalText(reason, "Reason", Deal.ReasonMaxLength);
  }

  /** Once the deal's month is locked, a refund creates clawbacks instead of lowering the commissionable amount. */
  recordRefund(
    request: { amount: number; refundDate: DateOnly; reason: string | null },
    dealPeriodLocked: boolean,
    today: DateOnly,
    recordedBy: string,
    now: Date,
  ): Refund {
    this.#ensureBooked();
    Money.amount(request.amount, "The refund");
    if (request.amount > this.remainingAmount) {
      throw new BusinessRuleError("refund_exceeds_deal", `Only ${Money.format(this.remainingAmount)} of deal ${this.reference} is left to refund.`);
    }
    if (request.refundDate < this.closeDate) {
      throw new BusinessRuleError("refund_before_close", `A refund cannot be dated before the deal closed on ${this.closeDate}.`);
    }
    if (request.refundDate > today) {
      throw new BusinessRuleError("refund_in_future", "A refund cannot be dated in the future.");
    }
    const refund = new Refund(0, {
      amount: request.amount,
      refundDate: request.refundDate,
      reason: Guard.optionalText(request.reason, "Reason", Refund.ReasonMaxLength),
      createsClawback: dealPeriodLocked,
      recordedBy: Guard.text(recordedBy, "Recorded by", ActorMaxLength),
      recordedAt: now,
    });
    this.#refunds.push(refund);
    return refund;
  }

  #ensureBooked(): void {
    if (this.status !== "Booked") {
      throw new BusinessRuleError("deal_voided", `Deal ${this.reference} is voided.`);
    }
  }

  #apply(details: DealDetails, reps: ReadonlyMap<number, SalesRep>, today: DateOnly): void {
    if (details.closeDate > today) {
      throw new BusinessRuleError("close_date_in_future", "A deal is recorded once it has closed; the close date cannot be in the future.");
    }
    const amount = Money.amount(details.amount, "The deal amount");
    const shares = DealSplits.validate(details.splits, reps, new Set(this.#splits.map((s) => s.repId)));
    this.#state.description = Guard.text(details.description, "Description", Deal.DescriptionMaxLength);
    this.#state.amount = amount;
    this.#state.closeDate = details.closeDate;
    this.#splits = shares.map((s) => new DealSplit(0, s.repId, s.sharePercent));
  }
}
