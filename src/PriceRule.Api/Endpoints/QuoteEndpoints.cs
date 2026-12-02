using PriceRule.Application.Quotes;

namespace PriceRule.Api.Endpoints;

public static class QuoteEndpoints
{
    public static IEndpointRouteBuilder MapQuoteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/quotes")
            .WithTags("Quotes")
            .MapPost("/", (QuoteRequest request, QuoteService service, CancellationToken ct) =>
                service.QuoteAsync(request, ct));

        return app;
    }
}
