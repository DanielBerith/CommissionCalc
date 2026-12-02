import { index, integer, real, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";
import type { StatementClawbackLine, StatementDealLine } from "../../domain/calculation/commission-calculator.js";
import type { TierLine } from "../../domain/plans/tier-calculator.js";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

export const commissionPlans = sqliteTable("commission_plans", {
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  code: text("code").notNull().unique(),
  name: text("name").notNull(),
  method: text("method").notNull(),
  tiers: text("tiers", { mode: "json" }).notNull().$type<{ from: number; ratePercent: number }[]>(),
  status: text("status").notNull(),
  createdAt: text("created_at").notNull(),
  activatedAt: text("activated_at"),
  retiredAt: text("retired_at"),
});

export const salesReps = sqliteTable("sales_reps", {
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  code: text("code").notNull().unique(),
  name: text("name").notNull(),
  isActive: integer("is_active", { mode: "boolean" }).notNull(),
  createdAt: text("created_at").notNull(),
});

export const planAssignments = sqliteTable(
  "plan_assignments",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    salesRepId: integer("sales_rep_id")
      .notNull()
      .references(() => salesReps.id, { onDelete: "cascade" }),
    planId: integer("plan_id")
      .notNull()
      .references(() => commissionPlans.id),
    effectiveFromStart: text("effective_from_start").notNull(),
    assignedBy: text("assigned_by").notNull(),
    assignedAt: text("assigned_at").notNull(),
  },
  (t) => [uniqueIndex("ux_plan_assignments_rep_month").on(t.salesRepId, t.effectiveFromStart)],
);

export const deals = sqliteTable(
  "deals",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    reference: text("reference").notNull().unique(),
    description: text("description").notNull(),
    amount: real("amount").notNull(),
    closeDate: text("close_date").notNull(),
    status: text("status").notNull(),
    createdAt: text("created_at").notNull(),
    voidedBy: text("voided_by"),
    voidedAt: text("voided_at"),
    voidReason: text("void_reason"),
  },
  (t) => [index("ix_deals_status_close_date").on(t.status, t.closeDate)],
);

export const dealSplits = sqliteTable(
  "deal_splits",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    dealId: integer("deal_id")
      .notNull()
      .references(() => deals.id, { onDelete: "cascade" }),
    repId: integer("rep_id")
      .notNull()
      .references(() => salesReps.id),
    sharePercent: real("share_percent").notNull(),
  },
  (t) => [uniqueIndex("ux_deal_splits_deal_rep").on(t.dealId, t.repId), index("ix_deal_splits_rep").on(t.repId)],
);

export const refunds = sqliteTable(
  "refunds",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    dealId: integer("deal_id")
      .notNull()
      .references(() => deals.id, { onDelete: "cascade" }),
    amount: real("amount").notNull(),
    refundDate: text("refund_date").notNull(),
    reason: text("reason"),
    createsClawback: integer("creates_clawback", { mode: "boolean" }).notNull(),
    recordedBy: text("recorded_by").notNull(),
    recordedAt: text("recorded_at").notNull(),
  },
  (t) => [index("ix_refunds_deal").on(t.dealId)],
);

export const clawbacks = sqliteTable(
  "clawbacks",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    dealId: integer("deal_id")
      .notNull()
      .references(() => deals.id),
    dealReference: text("deal_reference").notNull(),
    refundId: integer("refund_id")
      .notNull()
      .references(() => refunds.id),
    repId: integer("rep_id")
      .notNull()
      .references(() => salesReps.id),
    periodStart: text("period_start").notNull(),
    originalPeriodStart: text("original_period_start").notNull(),
    sharePercent: real("share_percent").notNull(),
    refundedCredit: real("refunded_credit").notNull(),
    ratePercent: real("rate_percent").notNull(),
    amount: real("amount").notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [index("ix_clawbacks_period_rep").on(t.periodStart, t.repId), index("ix_clawbacks_refund").on(t.refundId)],
);

export const commissionPeriods = sqliteTable("commission_periods", {
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  periodStart: text("period_start").notNull().unique(),
  status: text("status").notNull(),
  runCount: integer("run_count").notNull(),
  lastRunAt: text("last_run_at"),
  lastRunBy: text("last_run_by"),
  needsRerun: integer("needs_rerun", { mode: "boolean" }).notNull(),
  totalCommission: real("total_commission").notNull(),
  totalClawbacks: real("total_clawbacks").notNull(),
  statementCount: integer("statement_count").notNull(),
  lockedBy: text("locked_by"),
  lockedAt: text("locked_at"),
  createdAt: text("created_at").notNull(),
});

export const commissionStatements = sqliteTable(
  "commission_statements",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    periodStart: text("period_start").notNull(),
    repId: integer("rep_id")
      .notNull()
      .references(() => salesReps.id),
    repCode: text("rep_code").notNull(),
    repName: text("rep_name").notNull(),
    planId: integer("plan_id").references(() => commissionPlans.id),
    planCode: text("plan_code"),
    method: text("method"),
    sales: real("sales").notNull(),
    commission: real("commission").notNull(),
    effectiveRate: real("effective_rate").notNull(),
    clawbackTotal: real("clawback_total").notNull(),
    netPayable: real("net_payable").notNull(),
    deals: text("deals", { mode: "json" }).notNull().$type<StatementDealLine[]>(),
    tiers: text("tiers", { mode: "json" }).notNull().$type<TierLine[]>(),
    clawbacks: text("clawbacks", { mode: "json" }).notNull().$type<StatementClawbackLine[]>(),
    summary: text("summary").notNull(),
    status: text("status").notNull(),
    runNumber: integer("run_number").notNull(),
    calculatedAt: text("calculated_at").notNull(),
    finalizedAt: text("finalized_at"),
  },
  (t) => [uniqueIndex("ux_commission_statements_period_rep").on(t.periodStart, t.repId), index("ix_commission_statements_rep").on(t.repId)],
);
