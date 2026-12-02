import { CommissionPeriod } from "../../domain/periods/commission-period.js";
import { SalesPeriod } from "../../domain/common/sales-period.js";
import type { Transaction } from "../common/ports.js";
import type { Repositories } from "../repositories.js";

type Tx = Transaction<Repositories>;

export function lastLocked(tx: Tx): SalesPeriod | null {
  const start = tx.periods.lastLockedStart();
  return start === undefined ? null : SalesPeriod.of(start);
}

/** Opens the month if needed and marks a calculated month for another run. */
export function touch(tx: Tx, period: SalesPeriod): CommissionPeriod {
  CommissionPeriod.ensureOpen(period, lastLocked(tx));
  let record = tx.periods.get(period.start);
  if (!record) {
    record = tx.periods.add(CommissionPeriod.create(period, tx.now));
    tx.save();
  }
  record.markChanged();
  return record;
}

export function markChangedFrom(tx: Tx, from: SalesPeriod): void {
  for (const record of tx.periods.calculatedFrom(from.start)) {
    record.markChanged();
  }
}
