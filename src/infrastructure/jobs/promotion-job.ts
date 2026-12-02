import type { Clock } from "../../application/common/ports.js";
import { SystemActor } from "../../application/common/ports.js";
import type { PromotionService } from "../../application/promotions/promotion-service.js";
import { RepeatingJob, type JobLogger } from "./repeating-job.js";

export interface PromotionJobOptions {
  promotions: PromotionService;
  clock: Clock;
  intervalMs: number;
  logger?: JobLogger;
}

/** Starts and ends promotions on their dates: on start-up and then at a fixed interval. */
export function createPromotionJob(options: PromotionJobOptions): RepeatingJob {
  const { promotions, logger } = options;
  return new RepeatingJob({
    name: "Promotion schedule job",
    clock: options.clock,
    firstDelayMs: () => 0,
    nextDelayMs: () => options.intervalMs,
    work: async () => {
      const run = await promotions.runSchedule(SystemActor);
      if (run.started.length > 0 || run.ended.length > 0) {
        logger?.info(`Promotion schedule for ${run.date}: started ${run.started.join(", ") || "none"}; ended ${run.ended.join(", ") || "none"}.`);
      }
    },
    ...(logger ? { logger } : {}),
  });
}
