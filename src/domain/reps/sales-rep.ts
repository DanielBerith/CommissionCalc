import { ActorMaxLength } from "../auditing/audit-entry.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, Entity } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { SalesPeriod } from "../common/sales-period.js";
import type { CommissionPlan } from "../plans/commission-plan.js";

/** A plan a rep is paid on from a month onwards, until a later assignment takes over. */
export class PlanAssignment extends Entity {
  readonly planId: number;
  readonly effectiveFromStart: DateOnly;
  readonly assignedBy: string;
  readonly assignedAt: Date;

  constructor(id: number, planId: number, effectiveFromStart: DateOnly, assignedBy: string, assignedAt: Date) {
    super(id);
    this.planId = planId;
    this.effectiveFromStart = effectiveFromStart;
    this.assignedBy = assignedBy;
    this.assignedAt = assignedAt;
  }

  get effectiveFrom(): SalesPeriod {
    return SalesPeriod.of(this.effectiveFromStart);
  }
}

export interface SalesRepState {
  id: number;
  version: number;
  code: string;
  name: string;
  isActive: boolean;
  createdAt: Date;
}

export class SalesRep extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;
  #isActive: boolean;
  #assignments: PlanAssignment[];

  private constructor(state: SalesRepState, assignments: PlanAssignment[]) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
    this.#isActive = state.isActive;
    this.#assignments = [...assignments].sort((a, b) => compare(a.effectiveFromStart, b.effectiveFromStart));
  }

  static create(code: string, name: string, now: Date): SalesRep {
    return new SalesRep(
      {
        id: 0,
        version: 0,
        code: Guard.code(code, "Code", SalesRep.CodeMaxLength),
        name: Guard.text(name, "Name", SalesRep.NameMaxLength),
        isActive: true,
        createdAt: now,
      },
      [],
    );
  }

  static restore(state: SalesRepState, assignments: PlanAssignment[]): SalesRep {
    return new SalesRep(state, assignments);
  }

  get name(): string {
    return this.#name;
  }

  get isActive(): boolean {
    return this.#isActive;
  }

  get assignments(): readonly PlanAssignment[] {
    return this.#assignments;
  }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", SalesRep.NameMaxLength);
  }

  /** The plan the rep is paid on in a month: the latest assignment effective by then. */
  planFor(period: SalesPeriod): number | null {
    const start = period.start;
    return this.#assignments.filter((a) => a.effectiveFromStart <= start).at(-1)?.planId ?? null;
  }

  /** Locked statements keep their plan, so the month must come after the last locked one. */
  assignPlan(plan: CommissionPlan, effectiveFrom: SalesPeriod, lastLocked: SalesPeriod | null, assignedBy: string, now: Date): void {
    plan.ensureAssignable();
    if (lastLocked && !effectiveFrom.isAfter(lastLocked)) {
      throw new BusinessRuleError(
        "assignment_in_locked_period",
        `Period ${lastLocked} is locked; a new plan can take effect from ${lastLocked.next} at the earliest.`,
      );
    }
    if (this.planFor(effectiveFrom) === plan.id) {
      throw new BusinessRuleError("plan_already_assigned", `${this.code} is already on plan ${plan.code} in ${effectiveFrom}.`);
    }
    const start = effectiveFrom.start;
    const assignment = new PlanAssignment(0, plan.id, start, Guard.text(assignedBy, "Assigned by", ActorMaxLength), now);
    this.#assignments = [...this.#assignments.filter((a) => a.effectiveFromStart !== start), assignment].sort((a, b) =>
      compare(a.effectiveFromStart, b.effectiveFromStart),
    );
  }

  deactivate(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("rep_already_inactive", `Sales rep ${this.code} is already inactive.`);
    }
    this.#isActive = false;
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("rep_already_active", `Sales rep ${this.code} is already active.`);
    }
    this.#isActive = true;
  }
}

function compare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}
