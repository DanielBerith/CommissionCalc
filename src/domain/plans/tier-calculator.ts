import { round, sum } from "../common/numbers.js";
import { Money } from "../common/money.js";
import { CommissionTiers, type CommissionTier } from "./commission-tier.js";

export const TierMethods = ["Marginal", "Retroactive"] as const;
/** Marginal: each part of the sales earns the rate of its tier, like tax bands. Retroactive: all of it earns the rate of the highest tier reached. */
export type TierMethod = (typeof TierMethods)[number];

export interface TierLine {
  readonly from: number;
  readonly to: number | null;
  readonly ratePercent: number;
  readonly amount: number;
  readonly commission: number;
}

export class TierResult {
  readonly sales: number;
  readonly commission: number;
  readonly lines: readonly TierLine[];

  constructor(sales: number, commission: number, lines: readonly TierLine[]) {
    this.sales = sales;
    this.commission = commission;
    this.lines = lines;
  }

  /** The commission as a percentage of the sales, to two decimals; 0 without sales. */
  get effectiveRate(): number {
    return this.sales === 0 ? 0 : round((this.commission / this.sales) * 100, 2);
  }
}

export const TierCalculator = {
  calculate(sales: number, method: TierMethod, tiers: readonly CommissionTier[]): TierResult {
    if (sales < 0) {
      throw new RangeError("Sales cannot be negative.");
    }
    const reached = tiers.filter((t) => t.from <= sales).length - 1;
    const lines = tiers.map((tier, i) => {
      const to = CommissionTiers.upTo(tiers, i);
      const amount =
        method === "Marginal" ? Math.max(0, round(Math.min(sales, to ?? sales) - tier.from)) : i === reached && sales > 0 ? sales : 0;
      return { from: tier.from, to, ratePercent: tier.ratePercent, amount, commission: Money.round((amount * tier.ratePercent) / 100) };
    });
    return new TierResult(sales, sum(lines.map((l) => l.commission)), lines);
  },
};
