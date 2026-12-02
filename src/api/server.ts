import type { ClawbackCreated } from "../domain/clawbacks/clawback.js";
import type { PeriodCalculated, PeriodLocked } from "../domain/periods/period-events.js";
import { applyMigrations, openDatabase } from "../infrastructure/persistence/database.js";
import { seedSampleData } from "../infrastructure/seeding/sample-data.js";
import { SystemClock } from "../infrastructure/time/clocks.js";
import { buildApp } from "./app.js";
import { readBoolean, readInteger, readText } from "./settings.js";

const env = process.env;
const port = readInteger(env, "PORT", 5087, 1, 65535);
const host = readText(env, "HOST", "127.0.0.1");
const databasePath = readText(env, "DATABASE_PATH", "commissioncalc.db");
const seed = readBoolean(env, "SEED_SAMPLE_DATA", true);
const level = readText(env, "LOG_LEVEL", "info");

const database = openDatabase(databasePath);
applyMigrations(database);
const clock = new SystemClock();
const { server, services, events } = buildApp({ database, clock, logger: { level } });

events.register<PeriodCalculated>("PeriodCalculated", (event) =>
  server.log.info(`Period ${event.period} run ${event.runNumber}: ${event.statementCount} statements.`),
);
events.register<PeriodLocked>("PeriodLocked", (event) => server.log.info(`Period ${event.period} locked by ${event.lockedBy}.`));
events.register<ClawbackCreated>("ClawbackCreated", (event) => server.log.info(`Clawback of ${event.amount} in ${event.period}.`));

if (seed) {
  const seeded = await seedSampleData(services, clock);
  server.log.info(seeded ? "Sample data added." : "Sample data already present.");
}

for (const signal of ["SIGINT", "SIGTERM"] as const) {
  process.once(signal, () => {
    void server.close().then(() => process.exit(0));
  });
}

await server.listen({ port, host });
