import { Clawback } from "../../domain/clawbacks/clawback.js";
import { Deal, type DealStatus } from "../../domain/deals/deal.js";
import { DealSplit } from "../../domain/deals/deal-splits.js";
import { Refund } from "../../domain/deals/refund.js";
import { CommissionPeriod, type PeriodStatus } from "../../domain/periods/commission-period.js";
import { CommissionPlan, type PlanStatus } from "../../domain/plans/commission-plan.js";
import type { TierMethod } from "../../domain/plans/tier-calculator.js";
import { PlanAssignment, SalesRep } from "../../domain/reps/sales-rep.js";
import { CommissionStatement, type StatementStatus } from "../../domain/statements/commission-statement.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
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

export type AssignmentRow = typeof planAssignments.$inferSelect;
export type SplitRow = typeof dealSplits.$inferSelect;
export type RefundRow = typeof refunds.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(text: string | null): Date | null {
  return text === null ? null : new Date(text);
}

export const planMapping: AggregateMapping<CommissionPlan> = {
  entityType: "CommissionPlan",
  table: commissionPlans,
  row: (p) => ({
    code: p.code,
    name: p.name,
    method: p.method,
    tiers: p.tiers.map((t) => ({ from: t.from, ratePercent: t.ratePercent })),
    status: p.status,
    createdAt: p.createdAt.toISOString(),
    activatedAt: iso(p.activatedAt),
    retiredAt: iso(p.retiredAt),
  }),
};

export function restorePlan(row: typeof commissionPlans.$inferSelect): CommissionPlan {
  return CommissionPlan.restore({
    ...row,
    method: row.method as TierMethod,
    status: row.status as PlanStatus,
    createdAt: new Date(row.createdAt),
    activatedAt: moment(row.activatedAt),
    retiredAt: moment(row.retiredAt),
  });
}

const assignmentMapping: ChildMapping<SalesRep> = {
  entityType: "PlanAssignment",
  table: planAssignments,
  rows: (rep) =>
    rep.assignments.map((a) => ({
      entity: a,
      row: { salesRepId: rep.id, planId: a.planId, effectiveFromStart: a.effectiveFromStart, assignedBy: a.assignedBy, assignedAt: a.assignedAt.toISOString() },
    })),
};

export const repMapping: AggregateMapping<SalesRep> = {
  entityType: "SalesRep",
  table: salesReps,
  row: (r) => ({ code: r.code, name: r.name, isActive: r.isActive, createdAt: r.createdAt.toISOString() }),
  children: [assignmentMapping],
};

export function restoreRep(row: typeof salesReps.$inferSelect, assignments: readonly AssignmentRow[]): SalesRep {
  return SalesRep.restore(
    { ...row, createdAt: new Date(row.createdAt) },
    assignments.map((a) => new PlanAssignment(a.id, a.planId, a.effectiveFromStart, a.assignedBy, new Date(a.assignedAt))),
  );
}

const splitMapping: ChildMapping<Deal> = {
  entityType: "DealSplit",
  table: dealSplits,
  rows: (deal) => deal.splits.map((s) => ({ entity: s, row: { dealId: deal.id, repId: s.repId, sharePercent: s.sharePercent } })),
};

const refundMapping: ChildMapping<Deal> = {
  entityType: "Refund",
  table: refunds,
  rows: (deal) =>
    deal.refunds.map((r) => ({
      entity: r,
      row: {
        dealId: deal.id,
        amount: r.amount,
        refundDate: r.refundDate,
        reason: r.reason,
        createsClawback: r.createsClawback,
        recordedBy: r.recordedBy,
        recordedAt: r.recordedAt.toISOString(),
      },
    })),
};

export const dealMapping: AggregateMapping<Deal> = {
  entityType: "Deal",
  table: deals,
  row: (d) => ({
    reference: d.reference,
    description: d.description,
    amount: d.amount,
    closeDate: d.closeDate,
    status: d.status,
    createdAt: d.createdAt.toISOString(),
    voidedBy: d.voidedBy,
    voidedAt: iso(d.voidedAt),
    voidReason: d.voidReason,
  }),
  children: [splitMapping, refundMapping],
};

export function restoreDeal(row: typeof deals.$inferSelect, splits: readonly SplitRow[], refundRows: readonly RefundRow[]): Deal {
  return Deal.restore(
    { ...row, status: row.status as DealStatus, createdAt: new Date(row.createdAt), voidedAt: moment(row.voidedAt) },
    splits.map((s) => new DealSplit(s.id, s.repId, s.sharePercent)),
    refundRows.map((r) => new Refund(r.id, { ...r, recordedAt: new Date(r.recordedAt) })),
  );
}

export const clawbackMapping: AggregateMapping<Clawback> = {
  entityType: "Clawback",
  table: clawbacks,
  row: (c) => {
    const { id: _id, version: _version, createdAt, ...state } = c.state;
    return { ...state, createdAt: createdAt.toISOString() };
  },
};

export function restoreClawback(row: typeof clawbacks.$inferSelect): Clawback {
  return Clawback.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const periodMapping: AggregateMapping<CommissionPeriod> = {
  entityType: "CommissionPeriod",
  table: commissionPeriods,
  row: (p) => {
    const { id: _id, version: _version, lastRunAt, lockedAt, createdAt, ...state } = p.state;
    return { ...state, lastRunAt: iso(lastRunAt), lockedAt: iso(lockedAt), createdAt: createdAt.toISOString() };
  },
};

export function restorePeriod(row: typeof commissionPeriods.$inferSelect): CommissionPeriod {
  return CommissionPeriod.restore({
    ...row,
    status: row.status as PeriodStatus,
    lastRunAt: moment(row.lastRunAt),
    lockedAt: moment(row.lockedAt),
    createdAt: new Date(row.createdAt),
  });
}

export const statementMapping: AggregateMapping<CommissionStatement> = {
  entityType: "CommissionStatement",
  table: commissionStatements,
  row: (s) => {
    const { id: _id, version: _version, calculatedAt, finalizedAt, deals: dealLines, tiers, clawbacks: clawbackLines, ...state } = s.state;
    return {
      ...state,
      deals: dealLines.map((l) => ({ ...l })),
      tiers: tiers.map((l) => ({ ...l })),
      clawbacks: clawbackLines.map((l) => ({ ...l })),
      calculatedAt: calculatedAt.toISOString(),
      finalizedAt: iso(finalizedAt),
    };
  },
};

export function restoreStatement(row: typeof commissionStatements.$inferSelect): CommissionStatement {
  return CommissionStatement.restore({
    ...row,
    method: row.method as TierMethod | null,
    status: row.status as StatementStatus,
    calculatedAt: new Date(row.calculatedAt),
    finalizedAt: moment(row.finalizedAt),
  });
}
