import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function priceListRoutes(app: FastifyInstance, { priceLists }: Services): void {
  const base = "/api/price-lists";
  app.get(base, async (request) => priceLists.list(request.query));
  app.get(`${base}/:id`, async (request) => priceLists.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await priceLists.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => priceLists.update(actorOf(request), idParam(request), request.body));
  app.put(`${base}/:id/entries/:productId`, async (request) =>
    priceLists.setEntry(actorOf(request), idParam(request), idParam(request, "productId"), request.body),
  );
  app.delete(`${base}/:id/entries/:productId`, async (request) => priceLists.removeEntry(actorOf(request), idParam(request), idParam(request, "productId")));
  app.post(`${base}/:id/activate`, async (request) => priceLists.activate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/end`, async (request) => priceLists.end(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/archive`, async (request) => priceLists.archive(actorOf(request), idParam(request)));
  app.post(`${base}/:id/copy`, async (request, reply) => created(reply, base, await priceLists.copy(actorOf(request), idParam(request), request.body)));
}

export function promotionRoutes(app: FastifyInstance, { promotions }: Services): void {
  const base = "/api/promotions";
  app.get(base, async (request) => promotions.list(request.query));
  app.get(`${base}/:id`, async (request) => promotions.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await promotions.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => promotions.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/activate`, async (request) => promotions.activate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/cancel`, async (request) => promotions.cancel(actorOf(request), idParam(request), request.body));
  app.post(`${base}/run-schedule`, async (request) => promotions.runSchedule(actorOf(request)));
}

export function quoteRoutes(app: FastifyInstance, { quotes }: Services): void {
  app.post("/api/quotes", async (request) => quotes.quote(request.body));
}
