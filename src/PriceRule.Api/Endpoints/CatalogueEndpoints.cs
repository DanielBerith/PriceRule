using PriceRule.Application.Catalogue;
using PriceRule.Application.Quotes;

namespace PriceRule.Api.Endpoints;

public static class CatalogueEndpoints
{
    public static IEndpointRouteBuilder MapCatalogueEndpoints(this IEndpointRouteBuilder app)
    {
        var categories = app.MapGroup("/api/categories").WithTags("Categories");

        categories.MapGet("/", ([AsParameters] CategoryQuery query, CategoryService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        categories.MapGet("/{id:int}", (int id, CategoryService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        categories.MapPost("/", async (CreateCategoryRequest request, CategoryService service, CancellationToken ct) =>
        {
            var category = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/categories/{category.Id}", category);
        });

        categories.MapPut("/{id:int}", (int id, RenameCategoryRequest request, CategoryService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        var products = app.MapGroup("/api/products").WithTags("Products");

        products.MapGet("/", ([AsParameters] ProductQuery query, ProductService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        products.MapGet("/{id:int}", (int id, ProductService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        products.MapPost("/", async (CreateProductRequest request, ProductService service, CancellationToken ct) =>
        {
            var product = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/products/{product.Id}", product);
        });

        products.MapPut("/{id:int}", (int id, UpdateProductRequest request, ProductService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        products.MapPost("/{id:int}/deactivate", (int id, ProductService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        products.MapPost("/{id:int}/activate", (int id, ProductService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        products.MapGet("/{id:int}/price", (int id, [AsParameters] ProductPriceQuery query, QuoteService service, CancellationToken ct) =>
            service.PriceProductAsync(id, query, ct));

        return app;
    }
}
