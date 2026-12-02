import { z } from "zod";
import type { Clawback } from "../../domain/clawbacks/clawback.js";
import { EntityNames } from "../../domain/entity-names.js";
import type { SalesRep } from "../../domain/reps/sales-rep.js";
import type { Paged } from "../common/paging.js";
import { pagingShape, parse, query } from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const clawbackQuery = z.object({
  repId: query.id(),
  dealId: query.id(),
  period: query.month(),
  originalPeriod: query.month(),
  ...pagingShape,
});

export interface ClawbackDto {
  id: number;
  dealId: number;
  dealReference: string;
  refundId: number;
  repId: number;
  repCode: string;
  period: string;
  originalPeriod: string;
  sharePercent: number;
  refundedCredit: number;
  ratePercent: number;
  amount: number;
  createdAt: Date;
}

export class ClawbackService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<ClawbackDto> {
    const filter = parse(clawbackQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.clawbacks.list({
        ...filter,
        periodStart: filter.period?.start,
        originalPeriodStart: filter.originalPeriod?.start,
      });
      const reps = tx.reps.byIds(page.items.map((c) => c.repId));
      return { ...page, items: page.items.map((c) => toClawbackDto(c, reps)) };
    });
  }

  get(id: number): ClawbackDto {
    return this.#uow.read((tx) => {
      const clawback = found(tx.clawbacks.get(id), EntityNames.clawback, id);
      return toClawbackDto(clawback, tx.reps.byIds([clawback.repId]));
    });
  }
}

export function toClawbackDto(clawback: Clawback, reps: ReadonlyMap<number, SalesRep>): ClawbackDto {
  const s = clawback.state;
  return {
    id: clawback.id,
    dealId: s.dealId,
    dealReference: s.dealReference,
    refundId: s.refundId,
    repId: s.repId,
    repCode: reps.get(s.repId)?.code ?? "",
    period: clawback.period.toString(),
    originalPeriod: clawback.originalPeriod.toString(),
    sharePercent: s.sharePercent,
    refundedCredit: s.refundedCredit,
    ratePercent: s.ratePercent,
    amount: s.amount,
    createdAt: s.createdAt,
  };
}
