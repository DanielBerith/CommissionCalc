import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { StatusTransitions } from "../common/status-transitions.js";
import { CommissionTiers, type CommissionTier } from "./commission-tier.js";
import { TierMethods, type TierMethod } from "./tier-calculator.js";

export const PlanStatuses = ["Draft", "Active", "Retired"] as const;
export type PlanStatus = (typeof PlanStatuses)[number];

export interface PlanState {
  id: number;
  version: number;
  code: string;
  name: string;
  method: TierMethod;
  tiers: readonly CommissionTier[];
  status: PlanStatus;
  createdAt: Date;
  activatedAt: Date | null;
  retiredAt: Date | null;
}

export class CommissionPlan extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;
  static readonly Transitions = new StatusTransitions<PlanStatus>("Commission plan", PlanStatuses)
    .allow("Draft", "Active")
    .allow("Active", "Retired");

  readonly code: string;
  readonly createdAt: Date;
  #state: PlanState;

  private constructor(state: PlanState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
  }

  static create(code: string, name: string, method: TierMethod, tiers: readonly CommissionTier[], now: Date): CommissionPlan {
    return new CommissionPlan({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", CommissionPlan.CodeMaxLength),
      ...checked(name, method, tiers),
      status: "Draft",
      createdAt: now,
      activatedAt: null,
      retiredAt: null,
    });
  }

  static restore(state: PlanState): CommissionPlan {
    return new CommissionPlan(state);
  }

  get name(): string {
    return this.#state.name;
  }

  get method(): TierMethod {
    return this.#state.method;
  }

  get tiers(): readonly CommissionTier[] {
    return this.#state.tiers;
  }

  get status(): PlanStatus {
    return this.#state.status;
  }

  get activatedAt(): Date | null {
    return this.#state.activatedAt;
  }

  get retiredAt(): Date | null {
    return this.#state.retiredAt;
  }

  get allowedTransitions(): PlanStatus[] {
    return CommissionPlan.Transitions.allowedFrom(this.status);
  }

  describe(): string {
    return `${this.method}: ${CommissionTiers.describe(this.tiers)}`;
  }

  update(name: string, method: TierMethod, tiers: readonly CommissionTier[]): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError(
        "plan_not_draft",
        `Plan ${this.code} is ${this.status}; only a draft can be changed, so statements already made keep their meaning.`,
      );
    }
    Object.assign(this.#state, checked(name, method, tiers));
  }

  activate(now: Date): void {
    CommissionPlan.Transitions.ensureCanTransition(this.status, "Active");
    this.#state.status = "Active";
    this.#state.activatedAt = now;
  }

  retire(now: Date): void {
    CommissionPlan.Transitions.ensureCanTransition(this.status, "Retired");
    this.#state.status = "Retired";
    this.#state.retiredAt = now;
  }

  ensureAssignable(): void {
    if (this.status !== "Active") {
      throw new BusinessRuleError("plan_not_active", `Plan ${this.code} is ${this.status}; only an active plan can be assigned.`);
    }
  }
}

function checked(name: string, method: TierMethod, tiers: readonly CommissionTier[]): Pick<PlanState, "name" | "method" | "tiers"> {
  if (!TierMethods.includes(method)) {
    throw new BusinessRuleError("invalid_method", "The tier method is not valid.");
  }
  return { name: Guard.text(name, "Name", CommissionPlan.NameMaxLength), method, tiers: CommissionTiers.validate(tiers) };
}
