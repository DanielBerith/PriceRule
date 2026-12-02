import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";

export interface CustomerState {
  id: number;
  version: number;
  number: string;
  name: string;
  customerGroupId: number | null;
  isActive: boolean;
  createdAt: Date;
}

export class Customer extends AggregateRoot {
  static readonly NumberMaxLength = 20;
  static readonly NameMaxLength = 150;

  readonly number: string;
  readonly createdAt: Date;
  #name: string;
  #customerGroupId: number | null;
  #isActive: boolean;

  private constructor(state: CustomerState) {
    super(state.id, state.version);
    this.number = state.number;
    this.createdAt = state.createdAt;
    this.#name = state.name;
    this.#customerGroupId = state.customerGroupId;
    this.#isActive = state.isActive;
  }

  static create(number: string, name: string, customerGroupId: number | null, now: Date): Customer {
    return new Customer({
      id: 0,
      version: 0,
      number: Guard.code(number, "Customer number", Customer.NumberMaxLength),
      name: Guard.text(name, "Name", Customer.NameMaxLength),
      customerGroupId,
      isActive: true,
      createdAt: now,
    });
  }

  static restore(state: CustomerState): Customer {
    return new Customer(state);
  }

  get name(): string {
    return this.#name;
  }

  get customerGroupId(): number | null {
    return this.#customerGroupId;
  }

  get isActive(): boolean {
    return this.#isActive;
  }

  update(name: string, customerGroupId: number | null): void {
    this.#name = Guard.text(name, "Name", Customer.NameMaxLength);
    this.#customerGroupId = customerGroupId;
  }

  deactivate(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("customer_already_inactive", `Customer ${this.number} is already inactive.`);
    }
    this.#isActive = false;
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("customer_already_active", `Customer ${this.number} is already active.`);
    }
    this.#isActive = true;
  }

  ensureActive(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("customer_inactive", `Customer ${this.number} is inactive and cannot be quoted.`);
    }
  }
}
