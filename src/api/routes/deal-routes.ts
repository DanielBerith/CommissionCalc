import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function dealRoutes(app: FastifyInstance, { deals }: Services): void {
  const base = "/api/deals";
  app.get(base, async (request) => deals.list(request.query));
  app.get(`${base}/:id`, async (request) => deals.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await deals.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => deals.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/void`, async (request) => deals.void(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/refunds`, async (request, reply) => {
    const id = idParam(request);
    const result = await deals.refund(actorOf(request), id, request.body);
    return reply.code(201).header("location", `${base}/${id}`).send(result);
  });
}

export function clawbackRoutes(app: FastifyInstance, { clawbacks }: Services): void {
  const base = "/api/clawbacks";
  app.get(base, async (request) => clawbacks.list(request.query));
  app.get(`${base}/:id`, async (request) => clawbacks.get(idParam(request)));
}
