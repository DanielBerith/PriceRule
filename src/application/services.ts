import { AuditService } from "./audit/audit-service.js";
import { CategoryService } from "./catalogue/category-service.js";
import { ProductService } from "./catalogue/product-service.js";
import { CustomerGroupService } from "./customers/customer-group-service.js";
import { CustomerPriceService } from "./customers/customer-price-service.js";
import { CustomerService } from "./customers/customer-service.js";
import { PriceListService } from "./price-lists/price-list-service.js";
import { PromotionService } from "./promotions/promotion-service.js";
import { QuoteService } from "./quotes/quote-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";

export interface Services {
  categories: CategoryService;
  products: ProductService;
  customerGroups: CustomerGroupService;
  customers: CustomerService;
  customerPrices: CustomerPriceService;
  priceLists: PriceListService;
  promotions: PromotionService;
  quotes: QuoteService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork): Services {
  return {
    categories: new CategoryService(uow),
    products: new ProductService(uow),
    customerGroups: new CustomerGroupService(uow),
    customers: new CustomerService(uow),
    customerPrices: new CustomerPriceService(uow),
    priceLists: new PriceListService(uow),
    promotions: new PromotionService(uow),
    quotes: new QuoteService(uow),
    audit: new AuditService(uow),
  };
}
