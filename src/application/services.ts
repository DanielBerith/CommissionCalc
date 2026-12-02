import { AuditService } from "./audit/audit-service.js";
import { ClawbackService } from "./clawbacks/clawback-service.js";
import { DealService } from "./deals/deal-service.js";
import { PeriodService } from "./periods/period-service.js";
import { PlanService } from "./plans/plan-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";
import { RepService } from "./reps/rep-service.js";
import { StatementService } from "./statements/statement-service.js";

export interface Services {
  plans: PlanService;
  reps: RepService;
  deals: DealService;
  clawbacks: ClawbackService;
  periods: PeriodService;
  statements: StatementService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork): Services {
  return {
    plans: new PlanService(uow),
    reps: new RepService(uow),
    deals: new DealService(uow),
    clawbacks: new ClawbackService(uow),
    periods: new PeriodService(uow),
    statements: new StatementService(uow),
    audit: new AuditService(uow),
  };
}
