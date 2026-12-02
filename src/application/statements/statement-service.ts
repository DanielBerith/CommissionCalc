import { z } from "zod";
import type { StatementClawbackLine, StatementDealLine } from "../../domain/calculation/commission-calculator.js";
import { EntityNames } from "../../domain/entity-names.js";
import type { TierLine, TierMethod } from "../../domain/plans/tier-calculator.js";
import { StatementStatuses, type CommissionStatement, type StatementStatus } from "../../domain/statements/commission-statement.js";
import { mapPage, type Paged } from "../common/paging.js";
import { pagingShape, parse, query } from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const statementQuery = z.object({
  period: query.month(),
  repId: query.id(),
  status: query.oneOf(StatementStatuses),
  planId: query.id(),
  hasClawbacks: query.boolean(),
  ...pagingShape,
});

export interface StatementSummaryDto {
  id: number;
  period: string;
  repId: number;
  repCode: string;
  repName: string;
  planCode: string | null;
  sales: number;
  commission: number;
  effectiveRate: number;
  clawbackTotal: number;
  netPayable: number;
  dealCount: number;
  status: StatementStatus;
  runNumber: number;
  calculatedAt: Date;
}

export interface StatementDto extends Omit<StatementSummaryDto, "dealCount"> {
  planId: number | null;
  method: TierMethod | null;
  summary: string;
  deals: StatementDealLine[];
  tiers: TierLine[];
  clawbacks: StatementClawbackLine[];
  finalizedAt: Date | null;
}

export class StatementService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<StatementSummaryDto> {
    const filter = parse(statementQuery, input);
    return this.#uow.read((tx) => mapPage(tx.statements.list({ ...filter, periodStart: filter.period?.start }), toStatementSummary));
  }

  get(id: number): StatementDto {
    return this.#uow.read((tx) => {
      const statement = found(tx.statements.get(id), EntityNames.statement, id);
      const s = statement.state;
      const { dealCount: _dealCount, ...summary } = toStatementSummary(statement);
      return {
        ...summary,
        planId: s.planId,
        method: s.method,
        summary: s.summary,
        deals: [...s.deals],
        tiers: [...s.tiers],
        clawbacks: [...s.clawbacks],
        finalizedAt: s.finalizedAt,
      };
    });
  }
}

export function toStatementSummary(statement: CommissionStatement): StatementSummaryDto {
  const s = statement.state;
  return {
    id: statement.id,
    period: statement.period.toString(),
    repId: s.repId,
    repCode: s.repCode,
    repName: s.repName,
    planCode: s.planCode,
    sales: s.sales,
    commission: s.commission,
    effectiveRate: s.effectiveRate,
    clawbackTotal: s.clawbackTotal,
    netPayable: s.netPayable,
    dealCount: s.deals.length,
    status: s.status,
    runNumber: s.runNumber,
    calculatedAt: s.calculatedAt,
  };
}
