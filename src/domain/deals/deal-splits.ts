import { Entity } from "../common/entity.js";
import { BusinessRuleError, NotFoundError } from "../common/errors.js";
import { Money } from "../common/money.js";
import { round, sum } from "../common/numbers.js";
import { EntityNames } from "../entity-names.js";
import type { SalesRep } from "../reps/sales-rep.js";

export interface SplitShare {
  readonly repId: number;
  readonly sharePercent: number;
}

export class DealSplit extends Entity {
  readonly repId: number;
  readonly sharePercent: number;

  constructor(id: number, repId: number, sharePercent: number) {
    super(id);
    this.repId = repId;
    this.sharePercent = sharePercent;
  }
}

export const DealSplits = {
  MaxReps: 5,

  /** New reps on a deal must be active; reps already credited with it may have left since. */
  validate(shares: readonly SplitShare[], reps: ReadonlyMap<number, SalesRep>, alreadyCredited: ReadonlySet<number> = new Set()): SplitShare[] {
    if (shares.length === 0 || shares.length > DealSplits.MaxReps) {
      throw new BusinessRuleError("invalid_split", `A deal is split between 1 and ${DealSplits.MaxReps} reps.`);
    }
    const repeated = shares.find((s, i) => shares.findIndex((other) => other.repId === s.repId) !== i);
    if (repeated) {
      const code = reps.get(repeated.repId)?.code ?? String(repeated.repId);
      throw new BusinessRuleError("duplicate_split_rep", `Rep ${code} is named more than once in the split.`);
    }
    for (const share of shares) {
      const rep = reps.get(share.repId);
      if (!rep) {
        throw new NotFoundError(EntityNames.rep, share.repId);
      }
      if (!rep.isActive && !alreadyCredited.has(rep.id)) {
        throw new BusinessRuleError("rep_inactive", `Sales rep ${rep.code} is inactive and cannot be credited with new deals.`);
      }
      Money.percentage(share.sharePercent, `${rep.code}'s share`, false);
    }
    const total = sum(shares.map((s) => s.sharePercent));
    if (total !== 100) {
      throw new BusinessRuleError("split_not_100", `The shares add up to ${Money.percent(total)}; they must add up to 100%.`);
    }
    return shares.map((s) => ({ repId: s.repId, sharePercent: s.sharePercent }));
  },

  /**
   * Divides an amount between the shares in cents. Each share is rounded, and the last takes what rounding left over,
   * so the parts always add up to the amount.
   */
  divide(amount: number, sharePercents: readonly number[]): number[] {
    const parts: number[] = [];
    sharePercents.forEach((share, i) => {
      parts.push(i === sharePercents.length - 1 ? round(amount - sum(parts)) : Money.round((amount * share) / 100));
    });
    return parts;
  },
};
