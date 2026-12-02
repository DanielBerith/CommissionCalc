import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";

export interface CommissionTier {
  readonly from: number;
  readonly ratePercent: number;
}

export const CommissionTiers = {
  MaxTiers: 10,

  validate(tiers: readonly CommissionTier[]): CommissionTier[] {
    if (tiers.length === 0 || tiers.length > CommissionTiers.MaxTiers) {
      throw new BusinessRuleError("invalid_tiers", `A plan has between 1 and ${CommissionTiers.MaxTiers} tiers.`);
    }
    if (tiers[0]?.from !== 0) {
      throw new BusinessRuleError("first_tier_not_zero", "The first tier starts at 0.");
    }
    tiers.forEach((tier, i) => {
      const below = tiers[i - 1];
      if (below) {
        Money.amount(tier.from, `Tier ${i + 1}'s start`);
        if (tier.from <= below.from) {
          throw new BusinessRuleError(
            "tiers_not_ascending",
            `Tier ${i + 1} starts at ${Money.format(tier.from)}, which is not above tier ${i}'s start of ${Money.format(below.from)}.`,
          );
        }
      }
      Money.percentage(tier.ratePercent, `Tier ${i + 1}'s rate`, true);
      if (below && tier.ratePercent < below.ratePercent) {
        throw new BusinessRuleError(
          "tier_rate_lower",
          `Tier ${i + 1}'s rate of ${Money.percent(tier.ratePercent)} is lower than tier ${i}'s rate of ${Money.percent(below.ratePercent)}; higher sales cannot earn a lower rate.`,
        );
      }
    });
    return tiers.map((t) => ({ from: t.from, ratePercent: t.ratePercent }));
  },

  upTo(tiers: readonly CommissionTier[], index: number): number | null {
    return tiers[index + 1]?.from ?? null;
  },

  describe(tiers: readonly CommissionTier[]): string {
    return tiers
      .map((t, i) => {
        const to = CommissionTiers.upTo(tiers, i);
        const rate = `${Money.percent(t.ratePercent)} from ${Money.format(t.from)}`;
        return to === null ? rate : `${rate} to ${Money.format(to)}`;
      })
      .join("; ");
  },
};
