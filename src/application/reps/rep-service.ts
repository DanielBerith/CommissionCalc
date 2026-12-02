import { z } from "zod";
import { dateOf } from "../../domain/common/dates.js";
import { SalesPeriod } from "../../domain/common/sales-period.js";
import { EntityNames } from "../../domain/entity-names.js";
import { SalesRep } from "../../domain/reps/sales-rep.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, id, month, object, pagingShape, parse, query, text } from "../common/validation.js";
import { lastLocked, markChangedFrom } from "../periods/period-records.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const createRepRequest = object({ code: code(SalesRep.CodeMaxLength), name: text(SalesRep.NameMaxLength) });
export const renameRepRequest = object({ name: text(SalesRep.NameMaxLength) });
export const assignPlanRequest = object({ planId: id(), effectiveFrom: month() });
export const repQuery = z.object({ search: query.text(), isActive: query.boolean(), planId: query.id(), hasPlan: query.boolean(), ...pagingShape });

export interface PlanAssignmentDto {
  effectiveFrom: string;
  planId: number;
  planCode: string;
  assignedBy: string;
  assignedAt: Date;
}

export interface RepDto {
  id: number;
  code: string;
  name: string;
  isActive: boolean;
  currentPlanId: number | null;
  currentPlanCode: string | null;
  assignments: PlanAssignmentDto[];
  createdAt: Date;
}

/** The current plan and the plan filters follow the month the request is made in. */
export class RepService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<RepDto> {
    const filter = parse(repQuery, input, (raw, add) => {
      if (raw.planId !== undefined && raw.planId !== "" && String(raw.hasPlan).toLowerCase() === "false") {
        add("hasPlan", "Cannot be false together with planId.");
      }
    });
    return this.#uow.read((tx) => {
      const page = tx.reps.list({ ...filter, monthStart: currentPeriod(tx).start });
      const plans = planCodes(tx);
      return { ...page, items: page.items.map((r) => toDto(tx, r, plans)) };
    });
  }

  get(id: number): RepDto {
    return this.#uow.read((tx) => toDto(tx, found(tx.reps.get(id), EntityNames.rep, id), planCodes(tx)));
  }

  create(actor: string, input: unknown): Promise<RepDto> {
    const request = parse(createRepRequest, input);
    return this.#uow.write(actor, (tx) => {
      const rep = SalesRep.create(request.code, request.name, tx.now);
      if (tx.reps.codeTaken(rep.code)) {
        throw new ConflictError(`Sales rep code ${rep.code} is already in use.`);
      }
      tx.reps.add(rep);
      tx.save();
      return toDto(tx, rep, planCodes(tx));
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<RepDto> {
    const request = parse(renameRepRequest, input);
    return this.#change(actor, id, (_tx, rep) => rep.rename(request.name));
  }

  deactivate(actor: string, id: number): Promise<RepDto> {
    return this.#change(actor, id, (_tx, rep) => rep.deactivate());
  }

  activate(actor: string, id: number): Promise<RepDto> {
    return this.#change(actor, id, (_tx, rep) => rep.activate());
  }

  assignPlan(actor: string, id: number, input: unknown): Promise<RepDto> {
    const request = parse(assignPlanRequest, input);
    return this.#change(actor, id, (tx, rep) => {
      const plan = found(tx.plans.get(request.planId), EntityNames.plan, request.planId);
      rep.assignPlan(plan, request.effectiveFrom, lastLocked(tx), tx.actor, tx.now);
      markChangedFrom(tx, request.effectiveFrom);
    });
  }

  #change(actor: string, id: number, change: (tx: Transaction<Repositories>, rep: SalesRep) => void): Promise<RepDto> {
    return this.#uow.write(actor, (tx) => {
      const rep = found(tx.reps.get(id), EntityNames.rep, id);
      change(tx, rep);
      tx.save();
      return toDto(tx, rep, planCodes(tx));
    });
  }
}

function currentPeriod(tx: Transaction<Repositories>): SalesPeriod {
  return SalesPeriod.of(dateOf(tx.now));
}

function planCodes(tx: Transaction<Repositories>): Map<number, string> {
  return new Map([...tx.plans.all()].map(([planId, plan]) => [planId, plan.code]));
}

function toDto(tx: Transaction<Repositories>, rep: SalesRep, plans: ReadonlyMap<number, string>): RepDto {
  const current = rep.planFor(currentPeriod(tx));
  return {
    id: rep.id,
    code: rep.code,
    name: rep.name,
    isActive: rep.isActive,
    currentPlanId: current,
    currentPlanCode: current === null ? null : (plans.get(current) ?? null),
    assignments: rep.assignments.map((a) => ({
      effectiveFrom: a.effectiveFrom.toString(),
      planId: a.planId,
      planCode: plans.get(a.planId) ?? "",
      assignedBy: a.assignedBy,
      assignedAt: a.assignedAt,
    })),
    createdAt: rep.createdAt,
  };
}
