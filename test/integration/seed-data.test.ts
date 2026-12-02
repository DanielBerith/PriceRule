import { afterAll, beforeAll, describe, expect, it } from "vitest";
import type { DateOnly } from "../../src/domain/common/dates.js";
import { seedSampleData } from "../../src/infrastructure/seeding/sample-data.js";
import { ok, problem } from "./support/client.js";
import { day, startApp, type TestApp } from "./support/harness.js";

let t: TestApp;

/** The sample data, loaded as of the test clock, covers each pricing case. */
beforeAll(async () => {
  t = await startApp({ seed: true });
});

afterAll(async () => {
  await t.close();
});

async function quote(customer: string | null, date: DateOnly | null, ...lines: [sku: string, quantity: number][]): Promise<any> {
  const customerId = customer === null ? null : (await t.api.page(`/api/customers?search=${customer}`)).items[0].id;
  return ok(await t.client.post("/api/quotes", { customerId, date, lines: lines.map(([sku, quantity]) => ({ sku, quantity })) }));
}

function line(result: any, sku: string): any {
  return result.lines.find((l: any) => l.sku === sku);
}

describe("the sample data", () => {
  it("is only added to an empty database", async () => {
    expect(await seedSampleData(t.app.uow, t.clock)).toBe(false);
    expect((await t.api.page("/api/categories")).totalCount).toBe(4);
    expect((await t.api.page("/api/products")).totalCount).toBe(11);
    expect((await t.api.page("/api/customers")).totalCount).toBe(6);
  });

  it("has past, current, next, group and draft price lists", async () => {
    const lists = new Map((await t.api.page("/api/price-lists?pageSize=50")).items.map((l: any) => [l.code, l]));
    const list = (code: string): any => lists.get(code);
    expect(list("GEN-PREVIOUS").status).toBe("Archived");
    expect([list("GEN-CURRENT").status, list("GEN-CURRENT").isInForceToday, list("GEN-CURRENT").validTo]).toEqual(["Active", true, day(29)]);
    expect([list("GEN-NEXT").status, list("GEN-NEXT").isInForceToday, list("GEN-NEXT").validFrom]).toEqual(["Active", false, day(30)]);
    expect([list("TRADE-2026").customerGroupCode, list("WHOLESALE-2026").customerGroupCode]).toEqual(["TRADE", "WHOLESALE"]);
    expect(list("WHOLESALE-NEXT").status).toBe("Draft");
    expect([...lists.keys()].slice(0, 3)).toEqual(["GEN-NEXT", "GEN-CURRENT", "GEN-PREVIOUS"]);
  });

  it("has promotions in every status", async () => {
    const statuses = new Map((await t.api.page("/api/promotions?pageSize=50")).items.map((p: any) => [p.code, p.status]));
    expect(statuses.size).toBe(10);
    expect(statuses.get("SPRING-TOOLS")).toBe("Running");
    expect(statuses.get("SUMMER-PAINT")).toBe("Scheduled");
    expect(statuses.get("WINTER-SALE")).toBe("Ended");
    expect(statuses.get("SAW-CLEARANCE")).toBe("Cancelled");
    expect(statuses.get("BRUSH-2")).toBe("Draft");
  });

  it("gives a trade customer trade prices, breaks and limited promotions", async () => {
    const result = await quote("C-001", null, ["TL-HAMMER", 1], ["PT-WHITE-5L", 2], ["FS-SCREW-100", 300], ["TL-LEVEL", 1]);
    expect(line(result, "TL-HAMMER").summary).toBe("TRADE-2026 20.00, then SPRING-TOOLS 18.00");
    expect(line(result, "PT-WHITE-5L").summary).toBe("GEN-CURRENT 39.00, then TRADE-PAINT 34.00");
    expect(line(result, "FS-SCREW-100").summary).toBe("TRADE-2026 5.20, then TRADE-2026 from 50 4.60, then BULK-SCREWS 4.23");
    expect([line(result, "TL-LEVEL").priceSource, line(result, "TL-LEVEL").netUnitPrice]).toEqual(["BasePrice", 18.9]);
    expect(result.netTotal).toBe(1373.9);
  });

  it("lets exclusive and combinable promotions each win somewhere", async () => {
    const result = await quote("C-003", null, ["SF-GLOVES", 1], ["TL-SAW", 1], ["TL-DRILL", 1]);
    expect(line(result, "SF-GLOVES").summary).toBe("GEN-CURRENT 6.80, then SAFETY-15 5.78");
    expect(line(result, "TL-SAW").summary).toBe("GEN-CURRENT 30.00, then SAW-DRILL-5 25.00");
    expect(line(result, "TL-DRILL").summary).toBe("GEN-CURRENT 119.00, then SPRING-TOOLS 107.10");
  });

  it("keeps an agreed price net and ignores an expired one", async () => {
    const result = await quote("C-004", null, ["TL-DRILL", 6], ["PT-WHITE-5L", 2]);
    const drill = line(result, "TL-DRILL");
    expect([drill.priceSource, drill.netUnitPrice]).toEqual(["CustomerPrice", 99]);
    expect(drill.rules.filter((r: any) => r.rule === "Promotion").every((r: any) => !r.applied)).toBe(true);
    expect(line(result, "PT-WHITE-5L").priceSource).toBe("GeneralPriceList");
  });

  it("falls back to general prices for a group without a list", async () => {
    const brush = line(await quote("C-005", null, ["PT-BRUSH", 1]), "PT-BRUSH");
    expect(brush.rules[0].reason).toBe("No price list for customer group EDU is in force on 2026-03-16.");
    expect(brush.netUnitPrice).toBe(11);
  });

  it("brings the next general list and the scheduled sale next month", async () => {
    const result = await quote("C-003", day(35), ["PT-WHITE-5L", 4], ["TL-HAMMER", 1]);
    expect(line(result, "PT-WHITE-5L").summary).toBe("GEN-NEXT 41.00, then GEN-NEXT from 4 38.00, then SUMMER-PAINT 30.40");
    expect(line(result, "TL-HAMMER").summary).toBe("GEN-NEXT 23.00");
  });

  it("gives wholesale customers their breaks and agreed helmet price", async () => {
    const result = await quote("C-002", null, ["FS-SCREW-100", 500], ["SF-HELMET", 2]);
    expect(line(result, "FS-SCREW-100").summary).toBe("WHOLESALE-2026 4.80, then WHOLESALE-2026 from 500 3.90, then BULK-SCREWS 3.59");
    expect([line(result, "SF-HELMET").priceSource, line(result, "SF-HELMET").netUnitPrice]).toEqual(["CustomerPrice", 14]);
  });

  it("cannot quote the inactive customer or product", async () => {
    const inactive = (await t.api.page("/api/customers?isActive=false")).items;
    expect(inactive.map((c: any) => c.number)).toEqual(["C-006"]);
    expect(problem(await t.client.post("/api/quotes", { customerId: inactive[0].id, lines: [{ sku: "TL-SAW", quantity: 1 }] }), 422).code).toBe("customer_inactive");
    expect(problem(await t.client.post("/api/quotes", { lines: [{ sku: "TL-PLANE", quantity: 1 }] }), 422).code).toBe("product_inactive");
  });

  it("has current, expired and future customer prices", async () => {
    const prices = (await t.api.page("/api/customer-prices?pageSize=50")).items;
    expect(prices).toHaveLength(4);
    expect(prices.filter((p: any) => p.isValidToday)).toHaveLength(2);
    expect(prices.some((p: any) => p.validTo === day(-31))).toBe(true);
    expect(prices.some((p: any) => p.validFrom === day(30))).toBe(true);
  });

  it("is audited as entered by the system", async () => {
    const entries = await t.api.page("/api/audit?entityType=PriceList&pageSize=100");
    expect(entries.totalCount).toBe(6);
    expect(entries.items.every((e: any) => e.actor === "system")).toBe(true);
  });
});
