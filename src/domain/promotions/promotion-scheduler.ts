import type { DateOnly } from "../common/dates.js";
import type { Promotion } from "./promotion.js";

export interface ScheduleChanges {
  started: Promotion[];
  ended: Promotion[];
}

/**
 * Starts scheduled promotions whose first day has come and ends running ones whose last day has passed. A promotion
 * missed for its whole range starts and ends in the same run, so both events are still raised.
 */
export const PromotionScheduler = {
  run(promotions: readonly Promotion[], today: DateOnly, now: Date): ScheduleChanges {
    const started: Promotion[] = [];
    const ended: Promotion[] = [];
    const ordered = [...promotions].sort((a, b) => a.startsOn.localeCompare(b.startsOn) || a.id - b.id);
    for (const promotion of ordered) {
      if (promotion.status === "Scheduled" && promotion.startsOn <= today) {
        promotion.start(today, now);
        started.push(promotion);
      }
      if (promotion.status === "Running" && promotion.endsOn < today) {
        promotion.end(today, now);
        ended.push(promotion);
      }
    }
    return { started, ended };
  },
};
