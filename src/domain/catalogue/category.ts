import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";

export interface NamedState {
  id: number;
  version: number;
  code: string;
  name: string;
  createdAt: Date;
}

/** A group of products, such as tools or fasteners; promotions can target a whole category. */
export class Category extends AggregateRoot {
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

  static create(code: string, name: string, now: Date): Category {
    return new Category({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", Category.CodeMaxLength),
      name: Guard.text(name, "Name", Category.NameMaxLength),
      createdAt: now,
    });
  }

  static restore(state: NamedState): Category {
    return new Category(state);
  }

  get name(): string {
    return this.#name;
  }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", Category.NameMaxLength);
  }
}
