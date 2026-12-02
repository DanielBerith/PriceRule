import { ActorMaxLength } from "../auditing/audit-entry.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, Entity } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { StatusTransitions } from "../common/status-transitions.js";
import { ValidityPeriod } from "../common/validity-period.js";
import type { PriceListActivated } from "./price-list-events.js";
import { VolumeBreaks, type VolumeBreak } from "./volume-breaks.js";

export const PriceListStatuses = ["Draft", "Active", "Archived"] as const;
export type PriceListStatus = (typeof PriceListStatuses)[number];

/** The price of one product on a price list, with its volume breaks. */
export class PriceListEntry extends Entity {
  readonly productId: number;
  #unitPrice: number;
  #breaks: VolumeBreak[];

  constructor(id: number, productId: number, unitPrice: number, breaks: readonly VolumeBreak[]) {
    super(id);
    this.productId = productId;
    this.#unitPrice = Money.price(unitPrice, "The unit price");
    this.#breaks = VolumeBreaks.validate(this.#unitPrice, breaks);
  }

  get unitPrice(): number {
    return this.#unitPrice;
  }

  get breaks(): readonly VolumeBreak[] {
    return this.#breaks;
  }

  /** The unit price for a quantity, and the volume break that gave it, if any. */
  priceFor(quantity: number): { unitPrice: number; applied: VolumeBreak | null } {
    const applied = VolumeBreaks.for(this.#breaks, quantity);
    return { unitPrice: applied?.unitPrice ?? this.#unitPrice, applied };
  }

  change(unitPrice: number, breaks: readonly VolumeBreak[]): void {
    const price = Money.price(unitPrice, "The unit price");
    this.#breaks = VolumeBreaks.validate(price, breaks);
    this.#unitPrice = price;
  }
}

export interface PriceListState {
  id: number;
  version: number;
  code: string;
  name: string;
  customerGroupId: number | null;
  validFrom: DateOnly;
  validTo: DateOnly | null;
  status: PriceListStatus;
  createdAt: Date;
  activatedBy: string | null;
  activatedAt: Date | null;
  archivedAt: Date | null;
}

/**
 * Prices for a period, for every customer (a general list) or for one customer group. Two active lists for the
 * same customers never overlap, so on any date at most one general list and one list per group apply.
 */
export class PriceList extends AggregateRoot {
  static readonly CodeMaxLength = 30;
  static readonly NameMaxLength = 100;
  static readonly MaxEntries = 500;
  static readonly Transitions = new StatusTransitions<PriceListStatus>("Price list", PriceListStatuses)
    .allow("Draft", "Active", "Archived")
    .allow("Active", "Archived");

  readonly code: string;
  readonly createdAt: Date;
  #state: PriceListState;
  #entries: PriceListEntry[];

  private constructor(state: PriceListState, entries: PriceListEntry[]) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
    this.#entries = entries;
  }

  static create(code: string, name: string, customerGroupId: number | null, period: ValidityPeriod, now: Date): PriceList {
    return new PriceList(
      {
        id: 0,
        version: 0,
        code: Guard.code(code, "Code", PriceList.CodeMaxLength),
        name: Guard.text(name, "Name", PriceList.NameMaxLength),
        customerGroupId,
        validFrom: period.from,
        validTo: period.to,
        status: "Draft",
        createdAt: now,
        activatedBy: null,
        activatedAt: null,
        archivedAt: null,
      },
      [],
    );
  }

  static restore(state: PriceListState, entries: PriceListEntry[]): PriceList {
    return new PriceList(state, entries);
  }

  get name(): string {
    return this.#state.name;
  }

  get customerGroupId(): number | null {
    return this.#state.customerGroupId;
  }

  get validFrom(): DateOnly {
    return this.#state.validFrom;
  }

  get validTo(): DateOnly | null {
    return this.#state.validTo;
  }

  get status(): PriceListStatus {
    return this.#state.status;
  }

  get activatedBy(): string | null {
    return this.#state.activatedBy;
  }

  get activatedAt(): Date | null {
    return this.#state.activatedAt;
  }

  get archivedAt(): Date | null {
    return this.#state.archivedAt;
  }

  get entries(): readonly PriceListEntry[] {
    return this.#entries;
  }

  get period(): ValidityPeriod {
    return new ValidityPeriod(this.#state.validFrom, this.#state.validTo);
  }

  get isGeneral(): boolean {
    return this.#state.customerGroupId === null;
  }

  get allowedTransitions(): PriceListStatus[] {
    return PriceList.Transitions.allowedFrom(this.status);
  }

  isInForceOn(date: DateOnly): boolean {
    return this.status === "Active" && this.period.contains(date);
  }

  entryFor(productId: number): PriceListEntry | undefined {
    return this.#entries.find((e) => e.productId === productId);
  }

  update(name: string, customerGroupId: number | null, period: ValidityPeriod): void {
    this.#ensureDraft();
    this.#state.name = Guard.text(name, "Name", PriceList.NameMaxLength);
    this.#state.customerGroupId = customerGroupId;
    this.#state.validFrom = period.from;
    this.#state.validTo = period.to;
  }

  setEntry(productId: number, unitPrice: number, breaks: readonly VolumeBreak[]): void {
    this.#ensureDraft();
    const existing = this.entryFor(productId);
    if (existing) {
      existing.change(unitPrice, breaks);
      return;
    }
    if (this.#entries.length >= PriceList.MaxEntries) {
      throw new BusinessRuleError("too_many_entries", `A price list can hold at most ${PriceList.MaxEntries} prices.`);
    }
    this.#entries.push(new PriceListEntry(0, productId, unitPrice, breaks));
  }

  removeEntry(productId: number): void {
    this.#ensureDraft();
    const entry = this.entryFor(productId);
    if (!entry) {
      throw new BusinessRuleError("entry_not_found", `Price list ${this.code} has no price for product ${productId}.`);
    }
    this.#entries = this.#entries.filter((e) => e !== entry);
  }

  /** Needs at least one price, a period that has not ended, and no overlap with another active list for the same customers. */
  activate(activeLists: readonly PriceList[], today: DateOnly, activatedBy: string, now: Date): void {
    PriceList.Transitions.ensureCanTransition(this.status, "Active");
    if (this.#entries.length === 0) {
      throw new BusinessRuleError("price_list_empty", `Price list ${this.code} has no prices and cannot be activated.`);
    }
    const period = this.period;
    if (period.hasEndedBefore(today)) {
      throw new BusinessRuleError("price_list_expired", `Price list ${this.code} applies ${period} and cannot be activated any more.`);
    }
    const clash = activeLists
      .filter((l) => l !== this && (this.isNew || l.id !== this.id) && l.status === "Active" && l.customerGroupId === this.customerGroupId && l.period.overlaps(period))
      .sort((a, b) => a.validFrom.localeCompare(b.validFrom))[0];
    if (clash) {
      throw new BusinessRuleError("price_list_overlap", `Price list ${this.code} overlaps active price list ${clash.code}, which applies ${clash.period}.`);
    }
    this.#state.status = "Active";
    this.#state.activatedBy = Guard.text(activatedBy, "Activated by", ActorMaxLength);
    this.#state.activatedAt = now;
    this.raise(
      (): PriceListActivated => ({
        type: "PriceListActivated",
        occurredAt: now,
        priceListId: this.id,
        code: this.code,
        customerGroupId: this.customerGroupId,
        validFrom: this.validFrom,
        validTo: this.validTo,
        activatedBy,
      }),
    );
  }

  /** Brings the end of an active list forward, for example to make room for the next list. */
  endOn(validTo: DateOnly, today: DateOnly): void {
    if (this.status !== "Active") {
      throw new BusinessRuleError("price_list_not_active", `Price list ${this.code} is ${this.status}; only an active list can be ended.`);
    }
    if (validTo < today) {
      throw new BusinessRuleError("end_in_past", "The end date cannot be before today.");
    }
    const current = this.validTo;
    if (current !== null && validTo >= current) {
      throw new BusinessRuleError("end_not_earlier", `The end date can only be brought forward; it is ${current}.`);
    }
    this.#state.validTo = new ValidityPeriod(this.validFrom, validTo).to;
  }

  archive(now: Date): void {
    PriceList.Transitions.ensureCanTransition(this.status, "Archived");
    this.#state.status = "Archived";
    this.#state.archivedAt = now;
  }

  copyAs(code: string, name: string, period: ValidityPeriod, now: Date): PriceList {
    const copy = PriceList.create(code, name, this.customerGroupId, period, now);
    copy.#entries = this.#entries.map((e) => new PriceListEntry(0, e.productId, e.unitPrice, e.breaks));
    return copy;
  }

  #ensureDraft(): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError("price_list_not_draft", `Price list ${this.code} is ${this.status}; only a draft can be changed.`);
    }
  }
}
