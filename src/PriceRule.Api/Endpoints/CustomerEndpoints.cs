using PriceRule.Application.Customers;

namespace PriceRule.Api.Endpoints;

public static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var groups = app.MapGroup("/api/customer-groups").WithTags("Customer groups");

        groups.MapGet("/", ([AsParameters] CustomerGroupQuery query, CustomerGroupService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        groups.MapGet("/{id:int}", (int id, CustomerGroupService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        groups.MapPost("/", async (CreateCustomerGroupRequest request, CustomerGroupService service, CancellationToken ct) =>
        {
            var group = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/customer-groups/{group.Id}", group);
        });

        groups.MapPut("/{id:int}", (int id, RenameCustomerGroupRequest request, CustomerGroupService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        var customers = app.MapGroup("/api/customers").WithTags("Customers");

        customers.MapGet("/", ([AsParameters] CustomerQuery query, CustomerService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        customers.MapGet("/{id:int}", (int id, CustomerService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        customers.MapPost("/", async (CreateCustomerRequest request, CustomerService service, CancellationToken ct) =>
        {
            var customer = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/customers/{customer.Id}", customer);
        });

        customers.MapPut("/{id:int}", (int id, UpdateCustomerRequest request, CustomerService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        customers.MapPost("/{id:int}/deactivate", (int id, CustomerService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        customers.MapPost("/{id:int}/activate", (int id, CustomerService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        var prices = app.MapGroup("/api/customer-prices").WithTags("Customer prices");

        prices.MapGet("/", ([AsParameters] CustomerPriceQuery query, CustomerPriceService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        prices.MapGet("/{id:int}", (int id, CustomerPriceService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        prices.MapPost("/", async (CreateCustomerPriceRequest request, CustomerPriceService service, CancellationToken ct) =>
        {
            var price = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/customer-prices/{price.Id}", price);
        });

        prices.MapPut("/{id:int}", (int id, UpdateCustomerPriceRequest request, CustomerPriceService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        prices.MapDelete("/{id:int}", async (int id, CustomerPriceService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return TypedResults.NoContent();
        });

        return app;
    }
}
