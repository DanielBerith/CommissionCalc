import { z } from "zod";
import { Clawback } from "../../domain/clawbacks/clawback.js";
import { ClawbackCalculator } from "../../domain/clawbacks/clawback-calculator.js";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import { SalesPeriod } from "../../domain/common/sales-period.js";
import { Deal, DealStatuses, type DealStatus } from "../../domain/deals/deal.js";
import { DealSplits } from "../../domain/deals/deal-splits.js";
import { Refund } from "../../domain/deals/refund.js";
import { EntityNames } from "../../domain/entity-names.js";
import type { SalesRep } from "../../domain/reps/sales-rep.js";
import { amount, percentage } from "../common/amounts.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { checkDateRange, code, date, id, list, object, optionalText, pagingShape, parse, query, text } from "../common/validation.js";
import { toClawbackDto, type ClawbackDto } from "../clawbacks/clawback-service.js";
import { lastLocked, touch } from "../periods/period-records.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

type Tx = Transaction<Repositories>;

const detailsShape = {
  description: text(Deal.DescriptionMaxLength),
  amount: amount(),
  closeDate: date(),
  splits: list(object({ repId: id(), sharePercent: percentage(false) }), { min: 1, max: DealSplits.MaxReps, minMessage: "Required." }),
};
export const createDealRequest = object({ reference: code(Deal.ReferenceMaxLength), ...detailsShape });
export const updateDealRequest = object(detailsShape);
export const voidDealRequest = object({ reason: optionalText(Deal.ReasonMaxLength) });
export const refundRequest = object({ amount: amount(), refundDate: date(), reason: optionalText(Refund.ReasonMaxLength) });
export const dealQuery = z
  .object({
    search: query.text(),
    repId: query.id(),
    period: query.month(),
    closedFrom: query.date(),
    closedTo: query.date(),
    status: query.oneOf(DealStatuses),
    hasRefunds: query.boolean(),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.closedFrom, value.closedTo, ctx, "closedTo", "closedFrom"));

export interface DealSplitDto {
  repId: number;
  repCode: string;
  repName: string;
  sharePercent: number;
  credited: number;
}

export interface RefundDto {
  id: number;
  amount: number;
  refundDate: DateOnly;
  reason: string | null;
  createsClawback: boolean;
  recordedBy: string;
  recordedAt: Date;
}

export interface DealDto {
  id: number;
  reference: string;
  description: string;
  amount: number;
  closeDate: DateOnly;
  period: string;
  status: DealStatus;
  allowedTransitions: DealStatus[];
  refundedAmount: number;
  commissionableAmount: number;
  remainingAmount: number;
  splits: DealSplitDto[];
  refunds: RefundDto[];
  voidedBy: string | null;
  voidedAt: Date | null;
  voidReason: string | null;
  createdAt: Date;
}

export interface RefundResultDto {
  deal: DealDto;
  refund: RefundDto;
  clawbacks: ClawbackDto[];
  outcome: string;
}

/** Every change runs under the write lock, so it cannot slip between a month's run and its lock. */
export class DealService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<DealDto> {
    const filter = parse(dealQuery, input);
    return this.#uow.read((tx) => {
      const closedFrom = latest(filter.closedFrom, filter.period?.start);
      const closedTo = earliest(filter.closedTo, filter.period?.end);
      const page = tx.deals.list({ ...filter, closedFrom, closedTo });
      const reps = tx.reps.byIds(page.items.flatMap((d) => d.splits.map((s) => s.repId)));
      return { ...page, items: page.items.map((d) => toDealDto(d, reps)) };
    });
  }

  get(id: number): DealDto {
    return this.#uow.read((tx) => dto(tx, found(tx.deals.get(id), EntityNames.deal, id)));
  }

  create(actor: string, input: unknown): Promise<DealDto> {
    const request = parse(createDealRequest, input);
    return this.#uow.write(actor, (tx) => {
      const reps = tx.reps.byIds(request.splits.map((s) => s.repId));
      const deal = Deal.create(request.reference, request, reps, dateOf(tx.now), tx.now);
      if (tx.deals.referenceTaken(deal.reference)) {
        throw new ConflictError(`Deal reference ${deal.reference} is already in use.`);
      }
      touch(tx, deal.period);
      tx.deals.add(deal);
      tx.save();
      return dto(tx, deal);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<DealDto> {
    const request = parse(updateDealRequest, input);
    return this.#uow.write(actor, (tx) => {
      const deal = found(tx.deals.get(id), EntityNames.deal, id);
      const reps = tx.reps.byIds(request.splits.map((s) => s.repId));
      touch(tx, deal.period);
      deal.change(request, reps, dateOf(tx.now));
      touch(tx, deal.period);
      tx.save();
      return dto(tx, deal);
    });
  }

  void(actor: string, id: number, input: unknown): Promise<DealDto> {
    const request = parse(voidDealRequest, input);
    return this.#uow.write(actor, (tx) => {
      const deal = found(tx.deals.get(id), EntityNames.deal, id);
      touch(tx, deal.period);
      deal.void(tx.actor, request.reason, tx.now);
      tx.save();
      return dto(tx, deal);
    });
  }

  refund(actor: string, id: number, input: unknown): Promise<RefundResultDto> {
    const request = parse(refundRequest, input);
    return this.#uow.write(actor, (tx) => {
      const deal = found(tx.deals.get(id), EntityNames.deal, id);
      const locked = lastLocked(tx);
      const dealPeriodLocked = locked !== null && !deal.period.isAfter(locked);
      const refund = deal.recordRefund(request, dealPeriodLocked, dateOf(tx.now), tx.actor, tx.now);
      const clawbacks: Clawback[] = [];
      if (dealPeriodLocked) {
        touch(tx, SalesPeriod.of(refund.refundDate));
        tx.save();
        for (const share of ClawbackCalculator.calculate(deal, refund.amount, effectiveRates(tx, deal))) {
          clawbacks.push(tx.clawbacks.add(Clawback.create(deal, refund, share, tx.now)));
        }
      } else {
        touch(tx, deal.period);
      }
      tx.save();
      const reps = tx.reps.byIds(deal.splits.map((s) => s.repId));
      return {
        deal: toDealDto(deal, reps),
        refund: toRefundDto(refund),
        clawbacks: clawbacks.map((c) => toClawbackDto(c, reps)),
        outcome: describeOutcome(deal, refund, clawbacks, reps),
      };
    });
  }
}

function effectiveRates(tx: Tx, deal: Deal): Map<number, number> {
  const repIds = new Set(deal.splits.map((s) => s.repId));
  return new Map(
    tx.statements
      .ofPeriod(deal.period.start)
      .filter((s) => repIds.has(s.repId))
      .map((s) => [s.repId, s.state.effectiveRate]),
  );
}

function describeOutcome(deal: Deal, refund: Refund, clawbacks: readonly Clawback[], reps: ReadonlyMap<number, SalesRep>): string {
  if (!refund.createsClawback) {
    return (
      `Period ${deal.period} is not locked, so the refund lowers the amount commission is paid on for ${deal.reference} ` +
      `to ${Money.format(deal.commissionableAmount)}; run ${deal.period} again to update its statements.`
    );
  }
  if (clawbacks.length === 0) {
    return `Period ${deal.period} is locked, but no rep earned commission on ${deal.reference} there, so nothing is clawed back.`;
  }
  const parts = clawbacks.map((c) => {
    const s = c.state;
    return `${reps.get(s.repId)?.code ?? s.repId} gives back ${Money.format(s.amount)} (${Money.percent(s.ratePercent)} of ${Money.format(s.refundedCredit)})`;
  });
  return `Period ${deal.period} is locked, so the refund is clawed back in ${SalesPeriod.of(refund.refundDate)}: ${parts.join("; ")}.`;
}

function latest(a: DateOnly | undefined, b: DateOnly | undefined): DateOnly | undefined {
  return a === undefined ? b : b === undefined || a > b ? a : b;
}

function earliest(a: DateOnly | undefined, b: DateOnly | undefined): DateOnly | undefined {
  return a === undefined ? b : b === undefined || a < b ? a : b;
}

function dto(tx: Tx, deal: Deal): DealDto {
  return toDealDto(deal, tx.reps.byIds(deal.splits.map((s) => s.repId)));
}

function toDealDto(deal: Deal, reps: ReadonlyMap<number, SalesRep>): DealDto {
  return {
    id: deal.id,
    reference: deal.reference,
    description: deal.description,
    amount: deal.amount,
    closeDate: deal.closeDate,
    period: deal.period.toString(),
    status: deal.status,
    allowedTransitions: deal.allowedTransitions,
    refundedAmount: deal.refundedAmount,
    commissionableAmount: deal.commissionableAmount,
    remainingAmount: deal.remainingAmount,
    splits: deal.credits().map((c) => ({
      repId: c.repId,
      repCode: reps.get(c.repId)?.code ?? "",
      repName: reps.get(c.repId)?.name ?? "",
      sharePercent: c.sharePercent,
      credited: c.credited,
    })),
    refunds: [...deal.refunds].sort((a, b) => (a.refundDate < b.refundDate ? -1 : a.refundDate > b.refundDate ? 1 : a.id - b.id)).map(toRefundDto),
    voidedBy: deal.voidedBy,
    voidedAt: deal.voidedAt,
    voidReason: deal.voidReason,
    createdAt: deal.createdAt,
  };
}

function toRefundDto(refund: Refund): RefundDto {
  return {
    id: refund.id,
    amount: refund.amount,
    refundDate: refund.refundDate,
    reason: refund.reason,
    createsClawback: refund.createsClawback,
    recordedBy: refund.recordedBy,
    recordedAt: refund.recordedAt,
  };
}
