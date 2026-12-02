import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function customerGroupRoutes(app: FastifyInstance, { customerGroups }: Services): void {
  const base = "/api/customer-groups";
  app.get(base, async (request) => customerGroups.list(request.query));
  app.get(`${base}/:id`, async (request) => customerGroups.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await customerGroups.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => customerGroups.rename(actorOf(request), idParam(request), request.body));
}

export function customerRoutes(app: FastifyInstance, { customers }: Services): void {
  const base = "/api/customers";
  app.get(base, async (request) => customers.list(request.query));
  app.get(`${base}/:id`, async (request) => customers.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await customers.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => customers.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => customers.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => customers.activate(actorOf(request), idParam(request)));
}

export function customerPriceRoutes(app: FastifyInstance, { customerPrices }: Services): void {
  const base = "/api/customer-prices";
  app.get(base, async (request) => customerPrices.list(request.query));
  app.get(`${base}/:id`, async (request) => customerPrices.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await customerPrices.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => customerPrices.update(actorOf(request), idParam(request), request.body));
  app.delete(`${base}/:id`, async (request, reply) => {
    await customerPrices.delete(actorOf(request), idParam(request));
    return reply.code(204).send();
  });
}
