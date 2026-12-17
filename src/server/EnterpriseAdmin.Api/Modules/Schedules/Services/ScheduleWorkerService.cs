using EnterpriseAdmin.Api.Modules.Schedules.Configuration;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Schedules.Services;

public sealed partial class ScheduleWorkerService(
    ScheduleProcessor processor,
    IOptions<SchedulerOptions> options,
    TimeProvider clock,
    ILogger<ScheduleWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(options.Value.PollIntervalSeconds, 1, 300));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, clock, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await processor.ScanDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogScheduleScanFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Schedule scan iteration failed; will retry on next poll interval.")]
    private static partial void LogScheduleScanFailed(ILogger logger, Exception exception);
}
