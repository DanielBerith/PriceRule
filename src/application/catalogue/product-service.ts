import { z } from "zod";
import { Product } from "../../domain/catalogue/product.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { price } from "../common/prices.js";
import { code, id, object, pagingShape, parse, query, text } from "../common/validation.js";
import { Entities } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

const productShape = { name: text(Product.NameMaxLength), categoryId: id(), basePrice: price() };
export const createProductRequest = object({ sku: code(Product.SkuMaxLength), ...productShape });
export const updateProductRequest = object(productShape);
export const productQuery = z.object({ search: query.text(), categoryId: query.id(), isActive: query.boolean(), ...pagingShape });

export interface ProductDto {
  id: number;
  sku: string;
  name: string;
  categoryId: number;
  categoryCode: string;
  basePrice: number;
  isActive: boolean;
  createdAt: Date;
}

export class ProductService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<ProductDto> {
    const filter = parse(productQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.products.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): ProductDto {
    return this.#uow.read((tx) => dto(tx, found(tx.products.get(id), Entities.product, id)));
  }

  create(actor: string, input: unknown): Promise<ProductDto> {
    const request = parse(createProductRequest, input);
    return this.#uow.write(actor, (tx) => {
      found(tx.categories.get(request.categoryId), Entities.category, request.categoryId);
      const product = Product.create(request.sku, request, tx.now);
      if (tx.products.skuTaken(product.sku)) {
        throw new ConflictError(`SKU ${product.sku} is already in use.`);
      }
      tx.products.add(product);
      tx.save();
      return dto(tx, product);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<ProductDto> {
    const request = parse(updateProductRequest, input);
    return this.#uow.write(actor, (tx) => {
      const product = found(tx.products.get(id), Entities.product, id);
      found(tx.categories.get(request.categoryId), Entities.category, request.categoryId);
      product.update(request);
      return dto(tx, product);
    });
  }

  deactivate(actor: string, id: number): Promise<ProductDto> {
    return this.#change(actor, id, (p) => p.deactivate());
  }

  activate(actor: string, id: number): Promise<ProductDto> {
    return this.#change(actor, id, (p) => p.activate());
  }

  #change(actor: string, id: number, change: (product: Product) => void): Promise<ProductDto> {
    return this.#uow.write(actor, (tx) => {
      const product = found(tx.products.get(id), Entities.product, id);
      change(product);
      return dto(tx, product);
    });
  }
}

function toDtos(tx: Transaction<Repositories>, items: readonly Product[]): ProductDto[] {
  const codes = tx.categories.codes([...new Set(items.map((p) => p.categoryId))]);
  return items.map((p) => ({
    id: p.id,
    sku: p.sku,
    name: p.name,
    categoryId: p.categoryId,
    categoryCode: codes.get(p.categoryId) ?? "",
    basePrice: p.basePrice,
    isActive: p.isActive,
    createdAt: p.createdAt,
  }));
}

function dto(tx: Transaction<Repositories>, product: Product): ProductDto {
  return toDtos(tx, [product])[0]!;
}
