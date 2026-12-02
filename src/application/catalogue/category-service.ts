import { z } from "zod";
import { Category } from "../../domain/catalogue/category.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import { code, object, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import type { Transaction } from "../common/ports.js";

export const createCategoryRequest = object({ code: code(Category.CodeMaxLength), name: text(Category.NameMaxLength) });
export const renameCategoryRequest = object({ name: text(Category.NameMaxLength) });
export const categoryQuery = z.object({ search: query.text(), ...pagingShape });

export interface CategoryDto {
  id: number;
  code: string;
  name: string;
  productCount: number;
  createdAt: Date;
}

export class CategoryService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<CategoryDto> {
    const filter = parse(categoryQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.categories.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): CategoryDto {
    return this.#uow.read((tx) => dto(tx, found(tx.categories.get(id), Entities.category, id)));
  }

  create(actor: string, input: unknown): Promise<CategoryDto> {
    const request = parse(createCategoryRequest, input);
    return this.#uow.write(actor, (tx) => {
      const category = Category.create(request.code, request.name, tx.now);
      if (tx.categories.codeTaken(category.code)) {
        throw new ConflictError(`Category code ${category.code} is already in use.`);
      }
      tx.categories.add(category);
      tx.save();
      return dto(tx, category);
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<CategoryDto> {
    const request = parse(renameCategoryRequest, input);
    return this.#uow.write(actor, (tx) => {
      const category = found(tx.categories.get(id), Entities.category, id);
      category.rename(request.name);
      return dto(tx, category);
    });
  }
}

function toDtos(tx: Transaction<Repositories>, items: readonly Category[]): CategoryDto[] {
  const counts = tx.products.countByCategory(items.map((c) => c.id));
  return items.map((c) => ({ id: c.id, code: c.code, name: c.name, productCount: counts.get(c.id) ?? 0, createdAt: c.createdAt }));
}

function dto(tx: Transaction<Repositories>, category: Category): CategoryDto {
  return toDtos(tx, [category])[0]!;
}
