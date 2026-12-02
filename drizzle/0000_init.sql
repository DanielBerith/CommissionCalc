CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `clawbacks` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`deal_id` integer NOT NULL,
	`deal_reference` text NOT NULL,
	`refund_id` integer NOT NULL,
	`rep_id` integer NOT NULL,
	`period_start` text NOT NULL,
	`original_period_start` text NOT NULL,
	`share_percent` real NOT NULL,
	`refunded_credit` real NOT NULL,
	`rate_percent` real NOT NULL,
	`amount` real NOT NULL,
	`created_at` text NOT NULL,
	FOREIGN KEY (`deal_id`) REFERENCES `deals`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`refund_id`) REFERENCES `refunds`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`rep_id`) REFERENCES `sales_reps`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_clawbacks_period_rep` ON `clawbacks` (`period_start`,`rep_id`);--> statement-breakpoint
CREATE INDEX `ix_clawbacks_refund` ON `clawbacks` (`refund_id`);--> statement-breakpoint
CREATE TABLE `commission_periods` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`period_start` text NOT NULL,
	`status` text NOT NULL,
	`run_count` integer NOT NULL,
	`last_run_at` text,
	`last_run_by` text,
	`needs_rerun` integer NOT NULL,
	`total_commission` real NOT NULL,
	`total_clawbacks` real NOT NULL,
	`statement_count` integer NOT NULL,
	`locked_by` text,
	`locked_at` text,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `commission_periods_period_start_unique` ON `commission_periods` (`period_start`);--> statement-breakpoint
CREATE TABLE `commission_plans` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`method` text NOT NULL,
	`tiers` text NOT NULL,
	`status` text NOT NULL,
	`created_at` text NOT NULL,
	`activated_at` text,
	`retired_at` text
);
--> statement-breakpoint
CREATE UNIQUE INDEX `commission_plans_code_unique` ON `commission_plans` (`code`);--> statement-breakpoint
CREATE TABLE `commission_statements` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`period_start` text NOT NULL,
	`rep_id` integer NOT NULL,
	`rep_code` text NOT NULL,
	`rep_name` text NOT NULL,
	`plan_id` integer,
	`plan_code` text,
	`method` text,
	`sales` real NOT NULL,
	`commission` real NOT NULL,
	`effective_rate` real NOT NULL,
	`clawback_total` real NOT NULL,
	`net_payable` real NOT NULL,
	`deals` text NOT NULL,
	`tiers` text NOT NULL,
	`clawbacks` text NOT NULL,
	`summary` text NOT NULL,
	`status` text NOT NULL,
	`run_number` integer NOT NULL,
	`calculated_at` text NOT NULL,
	`finalized_at` text,
	FOREIGN KEY (`rep_id`) REFERENCES `sales_reps`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`plan_id`) REFERENCES `commission_plans`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_commission_statements_period_rep` ON `commission_statements` (`period_start`,`rep_id`);--> statement-breakpoint
CREATE INDEX `ix_commission_statements_rep` ON `commission_statements` (`rep_id`);--> statement-breakpoint
CREATE TABLE `deal_splits` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`deal_id` integer NOT NULL,
	`rep_id` integer NOT NULL,
	`share_percent` real NOT NULL,
	FOREIGN KEY (`deal_id`) REFERENCES `deals`(`id`) ON UPDATE no action ON DELETE cascade,
	FOREIGN KEY (`rep_id`) REFERENCES `sales_reps`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_deal_splits_deal_rep` ON `deal_splits` (`deal_id`,`rep_id`);--> statement-breakpoint
CREATE INDEX `ix_deal_splits_rep` ON `deal_splits` (`rep_id`);--> statement-breakpoint
CREATE TABLE `deals` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`reference` text NOT NULL,
	`description` text NOT NULL,
	`amount` real NOT NULL,
	`close_date` text NOT NULL,
	`status` text NOT NULL,
	`created_at` text NOT NULL,
	`voided_by` text,
	`voided_at` text,
	`void_reason` text
);
--> statement-breakpoint
CREATE UNIQUE INDEX `deals_reference_unique` ON `deals` (`reference`);--> statement-breakpoint
CREATE INDEX `ix_deals_status_close_date` ON `deals` (`status`,`close_date`);--> statement-breakpoint
CREATE TABLE `plan_assignments` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`sales_rep_id` integer NOT NULL,
	`plan_id` integer NOT NULL,
	`effective_from_start` text NOT NULL,
	`assigned_by` text NOT NULL,
	`assigned_at` text NOT NULL,
	FOREIGN KEY (`sales_rep_id`) REFERENCES `sales_reps`(`id`) ON UPDATE no action ON DELETE cascade,
	FOREIGN KEY (`plan_id`) REFERENCES `commission_plans`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_plan_assignments_rep_month` ON `plan_assignments` (`sales_rep_id`,`effective_from_start`);--> statement-breakpoint
CREATE TABLE `refunds` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`deal_id` integer NOT NULL,
	`amount` real NOT NULL,
	`refund_date` text NOT NULL,
	`reason` text,
	`creates_clawback` integer NOT NULL,
	`recorded_by` text NOT NULL,
	`recorded_at` text NOT NULL,
	FOREIGN KEY (`deal_id`) REFERENCES `deals`(`id`) ON UPDATE no action ON DELETE cascade
);
--> statement-breakpoint
CREATE INDEX `ix_refunds_deal` ON `refunds` (`deal_id`);--> statement-breakpoint
CREATE TABLE `sales_reps` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`is_active` integer NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `sales_reps_code_unique` ON `sales_reps` (`code`);