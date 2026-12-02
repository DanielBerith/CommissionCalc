import Fastify, { type FastifyInstance, type FastifyServerOptions } from "fastify";
import type { Clock } from "../application/common/ports.js";
import type { AppUnitOfWork, Repositories } from "../application/repositories.js";
import { createServices, type Services } from "../application/services.js";
import { EventDispatcher } from "../infrastructure/events/event-dispatcher.js";
import type { AppDatabase } from "../infrastructure/persistence/database.js";
import { createRepositories } from "../infrastructure/persistence/repositories.js";
import { SqliteUnitOfWork } from "../infrastructure/persistence/unit-of-work.js";
import { registerJsonBodies } from "./http.js";
import { registerProblemHandling } from "./problems.js";
import { auditRoutes } from "./routes/audit-routes.js";
import { clawbackRoutes, dealRoutes } from "./routes/deal-routes.js";
import { periodRoutes, statementRoutes } from "./routes/period-routes.js";
import { planRoutes, repRoutes } from "./routes/plan-routes.js";

export interface AppOptions {
  database: AppDatabase;
  clock: Clock;
  logger?: FastifyServerOptions["logger"];
}

export interface App {
  server: FastifyInstance;
  services: Services;
  events: EventDispatcher;
  uow: AppUnitOfWork;
}

export function buildApp(options: AppOptions): App {
  const server = Fastify({ logger: options.logger ?? false });
  const events = new EventDispatcher((message, error) => server.log.error({ err: error }, message));
  const uow = new SqliteUnitOfWork<Repositories>(options.database, options.clock, events, createRepositories);
  const services = createServices(uow);

  registerJsonBodies(server);
  registerProblemHandling(server);
  planRoutes(server, services);
  repRoutes(server, services);
  dealRoutes(server, services);
  clawbackRoutes(server, services);
  periodRoutes(server, services);
  statementRoutes(server, services);
  auditRoutes(server, services.audit);
  server.addHook("onClose", async () => options.database.close());
  return { server, services, events, uow };
}
