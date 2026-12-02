import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function categoryRoutes(app: FastifyInstance, { categories }: Services): void {
  const base = "/api/categories";
  app.get(base, async (request) => categories.list(request.query));
  app.get(`${base}/:id`, async (request) => categories.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await categories.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => categories.rename(actorOf(request), idParam(request), request.body));
}

export function productRoutes(app: FastifyInstance, { products, quotes }: Services): void {
  const base = "/api/products";
  app.get(base, async (request) => products.list(request.query));
  app.get(`${base}/:id`, async (request) => products.get(idParam(request)));
  app.get(`${base}/:id/price`, async (request) => quotes.priceProduct(idParam(request), request.query));
  app.post(base, async (request, reply) => created(reply, base, await products.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => products.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => products.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => products.activate(actorOf(request), idParam(request)));
}
