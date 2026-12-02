import type { DomainEvent } from "../common/entity.js";

export interface PeriodCalculated extends DomainEvent {
  readonly type: "PeriodCalculated";
  readonly periodId: number;
  readonly period: string;
  readonly runNumber: number;
  readonly statementCount: number;
  readonly totalCommission: number;
  readonly totalClawbacks: number;
  readonly calculatedBy: string;
}

export interface PeriodLocked extends DomainEvent {
  readonly type: "PeriodLocked";
  readonly periodId: number;
  readonly period: string;
  readonly totalCommission: number;
  readonly totalClawbacks: number;
  readonly lockedBy: string;
}
