import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function planRoutes(app: FastifyInstance, { plans }: Services): void {
  const base = "/api/plans";
  app.get(base, async (request) => plans.list(request.query));
  app.get(`${base}/:id`, async (request) => plans.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await plans.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => plans.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/activate`, async (request) => plans.activate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/retire`, async (request) => plans.retire(actorOf(request), idParam(request)));
  app.post(`${base}/:id/copy`, async (request, reply) => created(reply, base, await plans.copy(actorOf(request), idParam(request), request.body)));
  app.get(`${base}/:id/calculate`, async (request) => plans.calculate(idParam(request), request.query));
}

export function repRoutes(app: FastifyInstance, { reps }: Services): void {
  const base = "/api/reps";
  app.get(base, async (request) => reps.list(request.query));
  app.get(`${base}/:id`, async (request) => reps.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await reps.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => reps.rename(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => reps.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => reps.activate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/plan`, async (request) => reps.assignPlan(actorOf(request), idParam(request), request.body));
}
