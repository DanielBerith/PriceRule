using PriceRule.Application.Abstractions;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;
using PriceRule.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace PriceRule.IntegrationTests.Infrastructure;

/// <summary>
/// Runs the API against its own SQLite file, migrated on start-up, with a controllable clock. The promotion
/// schedule job is off; tests run the schedule through its endpoint.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Monday 16 March 2026, 09:00 UTC.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"pricerule-tests-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Time { get; } = new(StartTime);

    public RecordingEventHandler Events { get; } = new();

    protected virtual bool SeedSampleData => false;

    public TestApi Api(string actor = "user1") => new(this, actor);

    public HttpClient ClientFor(string actor)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Actor", actor);
        return client;
    }

    public async Task<T> WithDbContextAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }

        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:PriceRule", $"Data Source={_databasePath}");
        builder.UseSetting("Database:SeedSampleData", SeedSampleData ? "true" : "false");
        builder.UseSetting("PromotionSchedule:Enabled", "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IDomainEventHandler<PriceListActivated>>(Events);
            services.AddSingleton<IDomainEventHandler<PromotionStarted>>(Events);
            services.AddSingleton<IDomainEventHandler<PromotionEnded>>(Events);
        });
    }
}

public sealed class SeededApiFactory : ApiFactory
{
    protected override bool SeedSampleData => true;
}
