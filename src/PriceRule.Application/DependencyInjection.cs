using PriceRule.Application.Audit;
using PriceRule.Application.Catalogue;
using PriceRule.Application.Customers;
using PriceRule.Application.PriceLists;
using PriceRule.Application.Promotions;
using PriceRule.Application.Quotes;
using Microsoft.Extensions.DependencyInjection;

namespace PriceRule.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<CategoryService>();
        services.AddScoped<ProductService>();
        services.AddScoped<CustomerGroupService>();
        services.AddScoped<CustomerService>();
        services.AddScoped<CustomerPriceService>();
        services.AddScoped<PriceListService>();
        services.AddScoped<PromotionService>();
        services.AddScoped<QuoteService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
