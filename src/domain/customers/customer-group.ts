import type { NamedState } from "../catalogue/category.js";
import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";

/** Customers priced alike, such as trade or wholesale; a group can have its own price list and promotions. */
export class CustomerGroup extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;

  private constructor(state: NamedState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
  }

  static create(code: string, name: string, now: Date): CustomerGroup {
    return new CustomerGroup({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", CustomerGroup.CodeMaxLength),
      name: Guard.text(name, "Name", CustomerGroup.NameMaxLength),
      createdAt: now,
    });
  }

  static restore(state: NamedState): CustomerGroup {
    return new CustomerGroup(state);
  }

  get name(): string {
    return this.#name;
  }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", CustomerGroup.NameMaxLength);
  }
}
