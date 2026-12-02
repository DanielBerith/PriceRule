import type { DateOnly } from "../common/dates.js";
import type { DomainEvent } from "../common/entity.js";

export interface PriceListActivated extends DomainEvent {
  type: "PriceListActivated";
  priceListId: number;
  code: string;
  customerGroupId: number | null;
  validFrom: DateOnly;
  validTo: DateOnly | null;
  activatedBy: string;
}
