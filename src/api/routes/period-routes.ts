import type { FastifyInstance, FastifyRequest } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, idParam } from "../http.js";

function periodParam(request: FastifyRequest): string {
  return (request.params as { period: string }).period;
}

export function periodRoutes(app: FastifyInstance, { periods }: Services): void {
  const base = "/api/periods";
  app.get(base, async (request) => periods.list(request.query));
  app.get(`${base}/:period`, async (request) => periods.get(periodParam(request)));
  app.post(`${base}/:period/run`, async (request) => periods.run(actorOf(request), periodParam(request)));
  app.post(`${base}/:period/lock`, async (request) => periods.lock(actorOf(request), periodParam(request)));
}

export function statementRoutes(app: FastifyInstance, { statements }: Services): void {
  const base = "/api/statements";
  app.get(base, async (request) => statements.list(request.query));
  app.get(`${base}/:id`, async (request) => statements.get(idParam(request)));
}
