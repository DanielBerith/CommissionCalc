import { describe, expect, it } from "vitest";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { CommissionPlan } from "../../../src/domain/plans/commission-plan.js";
import { CommissionTiers } from "../../../src/domain/plans/commission-tier.js";
import { TierCalculator, type TierMethod } from "../../../src/domain/plans/tier-calculator.js";
import { codeOf, draftPlan, Now, ruleError, standard, tiers } from "../support/test-data.js";

describe("commission tiers", () => {
  it("are kept in their order when valid", () => {
    expect(CommissionTiers.validate(tiers([0, 3], [20_000, 5], [50_000, 8])).map((t) => t.from)).toEqual([0, 20_000, 50_000]);
  });

  it("number between one and ten", () => {
    expect(codeOf(() => CommissionTiers.validate([]))).toBe("invalid_tiers");
    const eleven = Array.from({ length: 11 }, (_, i) => ({ from: i * 1000, ratePercent: i }));
    expect(codeOf(() => CommissionTiers.validate(eleven))).toBe("invalid_tiers");
  });

  it("start at zero", () => {
    expect(codeOf(() => CommissionTiers.validate(tiers([1000, 3])))).toBe("first_tier_not_zero");
  });

  it("each start above the one before", () => {
    const error = ruleError(() => CommissionTiers.validate(tiers([0, 3], [20_000, 5], [20_000, 8])));
    expect([error.code, error.message]).toEqual(["tiers_not_ascending", "Tier 3 starts at 20,000.00, which is not above tier 2's start of 20,000.00."]);
  });

  it("never pay a lower rate higher up", () => {
    const error = ruleError(() => CommissionTiers.validate(tiers([0, 5], [10_000, 4.5])));
    expect([error.code, error.message]).toEqual([
      "tier_rate_lower",
      "Tier 2's rate of 4.5% is lower than tier 1's rate of 5%; higher sales cannot earn a lower rate.",
    ]);
  });

  it("may repeat a rate", () => {
    expect(CommissionTiers.validate(tiers([0, 5], [10_000, 5]))).toHaveLength(2);
  });

  it.each([-1, 100.5, 2.555])("refuse the rate %d", (rate) => {
    expect(codeOf(() => CommissionTiers.validate(tiers([0, rate])))).toBe("invalid_percentage");
  });

  it("can start with a 0% threshold", () => {
    expect(CommissionTiers.validate(tiers([0, 0], [5_000, 5]))[0]?.ratePercent).toBe(0);
  });

  it("start at amounts in cents", () => {
    expect(codeOf(() => CommissionTiers.validate(tiers([0, 3], [1000.001, 5])))).toBe("invalid_amount");
  });

  it("are described with their ranges", () => {
    expect(CommissionTiers.describe(tiers([0, 3], [20_000, 5.5]))).toBe("3% from 0.00 to 20,000.00; 5.5% from 20,000.00");
  });
});

describe("the tier calculator", () => {
  const bands = tiers([0, 3], [20_000, 5], [50_000, 8]);
  const seniorBands = tiers([0, 4], [30_000, 6], [60_000, 9]);

  it.each([
    [0, 0],
    [10_000, 300],
    [20_000, 600],
    [36_000, 1_400],
    [50_000, 2_100],
    [62_000, 3_060],
    [100_000, 6_100],
  ])("pays %d of marginal sales part by part: %d", (sales, commission) => {
    expect(TierCalculator.calculate(sales, "Marginal", bands).commission).toBe(commission);
  });

  it.each([
    [0, 0],
    [29_999.99, 1_200],
    [30_000, 1_800],
    [57_000, 3_420],
    [60_000, 5_400],
    [62_000, 5_580],
  ])("pays all of %d retroactive sales at the rate reached: %d", (sales, commission) => {
    expect(TierCalculator.calculate(sales, "Retroactive", seniorBands).commission).toBe(commission);
  });

  it("shows how much of marginal sales fell in each tier", () => {
    expect(TierCalculator.calculate(62_000, "Marginal", bands).lines).toEqual([
      { from: 0, to: 20_000, ratePercent: 3, amount: 20_000, commission: 600 },
      { from: 20_000, to: 50_000, ratePercent: 5, amount: 30_000, commission: 1_500 },
      { from: 50_000, to: null, ratePercent: 8, amount: 12_000, commission: 960 },
    ]);
  });

  it("puts all retroactive sales in the tier reached", () => {
    const result = TierCalculator.calculate(45_000, "Retroactive", bands);
    expect(result.lines.map((l) => l.amount)).toEqual([0, 45_000, 0]);
    expect([result.commission, result.effectiveRate]).toEqual([2_250, 5]);
  });

  it("rounds each tier's commission to cents", () => {
    expect(TierCalculator.calculate(333.33, "Marginal", tiers([0, 3.33])).commission).toBe(11.1);
  });

  it("keeps marginal amounts in cents", () => {
    const result = TierCalculator.calculate(20_000.3, "Marginal", bands);
    expect(result.lines.map((l) => l.amount)).toEqual([20_000, 0.3, 0]);
    expect(result.commission).toBe(600.02);
  });

  it.each([
    [36_000, 3.89],
    [20_000, 3],
    [0, 0],
  ])("gives an effective rate on %d of %d%%", (sales, rate) => {
    expect(TierCalculator.calculate(sales, "Marginal", bands).effectiveRate).toBe(rate);
  });

  it("pays nothing below a 0% threshold", () => {
    const result = TierCalculator.calculate(12_000, "Marginal", tiers([0, 0], [5_000, 5]));
    expect([result.commission, result.effectiveRate]).toEqual([350, 2.92]);
  });

  it("treats negative sales as a programming error", () => {
    expect(() => TierCalculator.calculate(-1, "Marginal", bands)).toThrow(RangeError);
  });
});

describe("a commission plan", () => {
  it("starts as a draft with a normalised code", () => {
    const plan = CommissionPlan.create(" std-2026 ", " Standard ", "Marginal", tiers([0, 3]), Now);
    expect([plan.code, plan.name, plan.status]).toEqual(["STD-2026", "Standard", "Draft"]);
    expect(plan.allowedTransitions).toEqual(["Active"]);
    expect(plan.describe()).toBe("Marginal: 3% from 0.00");
  });

  it("can change its method and tiers while a draft", () => {
    const plan = draftPlan(1, "STD", "Marginal", [0, 3]);
    plan.update("Renamed", "Retroactive", tiers([0, 2], [10_000, 4]));
    expect([plan.name, plan.method, plan.tiers.length]).toEqual(["Renamed", "Retroactive", 2]);
  });

  it("cannot change once active", () => {
    expect(codeOf(() => standard().update("Renamed", "Marginal", tiers([0, 3])))).toBe("plan_not_draft");
  });

  it("keeps its tiers when a change is refused", () => {
    const plan = draftPlan(1, "STD", "Marginal", [0, 3]);
    expect(codeOf(() => plan.update("Renamed", "Marginal", tiers([0, 5], [100, 4])))).toBe("tier_rate_lower");
    expect([plan.name, plan.tiers]).toEqual(["Plan STD", tiers([0, 3])]);
  });

  it("moves from draft to active to retired", () => {
    const plan = draftPlan(1, "STD", "Marginal", [0, 3]);
    const later = new Date(Now.getTime() + 30 * 86_400_000);
    plan.activate(Now);
    plan.retire(later);
    expect([plan.status, plan.activatedAt, plan.retiredAt]).toEqual(["Retired", Now, later]);
    expect(plan.allowedTransitions).toEqual([]);
  });

  it("cannot be retired as a draft or return once retired", () => {
    expect(() => draftPlan(1, "X", "Marginal", [0, 3]).retire(Now)).toThrow(InvalidStatusTransitionError);
    const retired = standard();
    retired.retire(Now);
    expect(() => retired.activate(Now)).toThrow("Commission plan cannot move from Retired to Active.");
  });

  it("can only be assigned while active", () => {
    expect(() => standard().ensureAssignable()).not.toThrow();
    expect(codeOf(() => draftPlan(1, "X", "Marginal", [0, 3]).ensureAssignable())).toBe("plan_not_active");
  });

  it("refuses an unknown method", () => {
    expect(codeOf(() => CommissionPlan.create("X", "X", "Linear" as TierMethod, tiers([0, 3]), Now))).toBe("invalid_method");
  });

  it("takes letters, digits and dashes in its code only", () => {
    expect(codeOf(() => CommissionPlan.create("STD 1", "X", "Marginal", tiers([0, 3]), Now))).toBe("invalid_code");
  });
});
