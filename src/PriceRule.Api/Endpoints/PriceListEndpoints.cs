using PriceRule.Application.PriceLists;

namespace PriceRule.Api.Endpoints;

public static class PriceListEndpoints
{
    public static IEndpointRouteBuilder MapPriceListEndpoints(this IEndpointRouteBuilder app)
    {
        var lists = app.MapGroup("/api/price-lists").WithTags("Price lists");

        lists.MapGet("/", ([AsParameters] PriceListQuery query, PriceListService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        lists.MapGet("/{id:int}", (int id, PriceListService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        lists.MapPost("/", async (CreatePriceListRequest request, PriceListService service, CancellationToken ct) =>
        {
            var list = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/price-lists/{list.Id}", list);
        });

        lists.MapPut("/{id:int}", (int id, UpdatePriceListRequest request, PriceListService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        lists.MapPut("/{id:int}/entries/{productId:int}", (int id, int productId, SetEntryRequest request, PriceListService service, CancellationToken ct) =>
            service.SetEntryAsync(id, productId, request, ct));

        lists.MapDelete("/{id:int}/entries/{productId:int}", (int id, int productId, PriceListService service, CancellationToken ct) =>
            service.RemoveEntryAsync(id, productId, ct));

        lists.MapPost("/{id:int}/activate", (int id, PriceListService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        lists.MapPost("/{id:int}/end", (int id, EndPriceListRequest request, PriceListService service, CancellationToken ct) =>
            service.EndAsync(id, request, ct));

        lists.MapPost("/{id:int}/archive", (int id, PriceListService service, CancellationToken ct) =>
            service.ArchiveAsync(id, ct));

        lists.MapPost("/{id:int}/copy", async (int id, CopyPriceListRequest request, PriceListService service, CancellationToken ct) =>
        {
            var copy = await service.CopyAsync(id, request, ct);
            return TypedResults.Created($"/api/price-lists/{copy.Id}", copy);
        });

        return app;
    }
}
