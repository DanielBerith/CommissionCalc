import { Money } from "../common/money.js";
import type { Deal } from "../deals/deal.js";
import { DealSplits } from "../deals/deal-splits.js";

export interface ClawbackShare {
  readonly repId: number;
  readonly sharePercent: number;
  readonly refundedCredit: number;
  readonly ratePercent: number;
  readonly amount: number;
}

/** Each rep gives back their part of the refund at the effective rate on their locked statement; under a cent is dropped. */
export const ClawbackCalculator = {
  calculate(deal: Deal, refundAmount: number, effectiveRates: ReadonlyMap<number, number>): ClawbackShare[] {
    const parts = DealSplits.divide(
      refundAmount,
      deal.splits.map((s) => s.sharePercent),
    );
    return deal.splits.flatMap((split, i) => {
      const rate = effectiveRates.get(split.repId);
      if (rate === undefined) {
        throw new Error(`Rep ${split.repId} has no statement for ${deal.period}, where deal ${deal.reference} was paid.`);
      }
      const part = parts[i] ?? 0;
      const amount = Money.round((part * rate) / 100);
      return amount > 0 ? [{ repId: split.repId, sharePercent: split.sharePercent, refundedCredit: part, ratePercent: rate, amount }] : [];
    });
  },
};
