using PriceRule.Application.Promotions;

namespace PriceRule.Api.Endpoints;

public static class PromotionEndpoints
{
    public static IEndpointRouteBuilder MapPromotionEndpoints(this IEndpointRouteBuilder app)
    {
        var promotions = app.MapGroup("/api/promotions").WithTags("Promotions");

        promotions.MapGet("/", ([AsParameters] PromotionQuery query, PromotionService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        promotions.MapGet("/{id:int}", (int id, PromotionService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        promotions.MapPost("/", async (CreatePromotionRequest request, PromotionService service, CancellationToken ct) =>
        {
            var promotion = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/promotions/{promotion.Id}", promotion);
        });

        promotions.MapPut("/{id:int}", (int id, UpdatePromotionRequest request, PromotionService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        promotions.MapPost("/{id:int}/activate", (int id, PromotionService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        promotions.MapPost("/{id:int}/cancel", (int id, CancelPromotionRequest? request, PromotionService service, CancellationToken ct) =>
            service.CancelAsync(id, request, ct));

        promotions.MapPost("/run-schedule", (PromotionService service, CancellationToken ct) =>
            service.RunScheduleAsync(ct));

        return app;
    }
}
