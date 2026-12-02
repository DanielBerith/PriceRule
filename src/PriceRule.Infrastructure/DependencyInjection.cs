using PriceRule.Application.Abstractions;
using PriceRule.Infrastructure.Events;
using PriceRule.Infrastructure.Jobs;
using PriceRule.Infrastructure.Persistence;
using PriceRule.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PriceRule.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "PriceRule";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<PromotionScheduleOptions>(configuration.GetSection(PromotionScheduleOptions.SectionName));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        services.AddSingleton<PromotionScheduleJob>();
        services.AddHostedService(provider => provider.GetRequiredService<PromotionScheduleJob>());
        return services;
    }
}
