using PriceRule.Application.Promotions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PriceRule.Infrastructure.Jobs;

public sealed class PromotionScheduleOptions
{
    public const string SectionName = "PromotionSchedule";

    public bool Enabled { get; set; } = true;

    /// <summary>How often the job brings promotion statuses up to date with the calendar.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Starts promotions on their first day and ends them after their last. It runs on start-up and then at a fixed
/// interval; a run with nothing due changes nothing, so running it often is harmless.
/// </summary>
public sealed partial class PromotionScheduleJob(
    IServiceScopeFactory scopeFactory,
    IOptions<PromotionScheduleOptions> options,
    TimeProvider timeProvider,
    ILogger<PromotionScheduleJob> logger) : BackgroundService
{
    /// <summary>Runs the schedule once and returns what changed, or null when the run failed.</summary>
    public async Task<ScheduleRunDto?> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<PromotionService>().RunScheduleAsync(cancellationToken);
            if (run.Started.Count > 0 || run.Ended.Count > 0)
            {
                LogRun(run.Date, run.Started.Count, run.Ended.Count);
            }

            return run;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception);
            return null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try
            {
                await Task.Delay(options.Value.CheckInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Promotion schedule job is disabled")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Promotion schedule for {Date}: {Started} started, {Ended} ended")]
    private partial void LogRun(DateOnly date, int started, int ended);

    [LoggerMessage(Level = LogLevel.Error, Message = "Promotion schedule job failed")]
    private partial void LogFailed(Exception exception);
}
