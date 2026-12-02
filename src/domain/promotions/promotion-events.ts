import type { DateOnly } from "../common/dates.js";
import type { DomainEvent } from "../common/entity.js";

export interface PromotionStarted extends DomainEvent {
  type: "PromotionStarted";
  promotionId: number;
  code: string;
  startsOn: DateOnly;
  endsOn: DateOnly;
}

/** Raised when a running promotion passes its last day, or is cancelled while running. */
export interface PromotionEnded extends DomainEvent {
  type: "PromotionEnded";
  promotionId: number;
  code: string;
  endsOn: DateOnly;
  wasCancelled: boolean;
}
