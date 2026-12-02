using System.Text.Json.Serialization;
using PriceRule.Api.Endpoints;
using PriceRule.Api.Http;
using PriceRule.Application;
using PriceRule.Application.Abstractions;
using PriceRule.Infrastructure;
using PriceRule.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();

app.MapCatalogueEndpoints();
app.MapCustomerEndpoints();
app.MapPriceListEndpoints();
app.MapPromotionEndpoints();
app.MapQuoteEndpoints();
app.MapAuditEndpoints();

await app.Services.InitialiseDatabaseAsync();
await app.RunAsync();
