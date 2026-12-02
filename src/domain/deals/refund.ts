import type { DateOnly } from "../common/dates.js";
import { Entity } from "../common/entity.js";

export class Refund extends Entity {
  static readonly ReasonMaxLength = 300;

  readonly amount: number;
  readonly refundDate: DateOnly;
  readonly reason: string | null;
  /** Whether the deal's month was locked when the refund was recorded, so commission is clawed back. */
  readonly createsClawback: boolean;
  readonly recordedBy: string;
  readonly recordedAt: Date;

  constructor(
    id: number,
    details: { amount: number; refundDate: DateOnly; reason: string | null; createsClawback: boolean; recordedBy: string; recordedAt: Date },
  ) {
    super(id);
    this.amount = details.amount;
    this.refundDate = details.refundDate;
    this.reason = details.reason;
    this.createsClawback = details.createsClawback;
    this.recordedBy = details.recordedBy;
    this.recordedAt = details.recordedAt;
  }
}
