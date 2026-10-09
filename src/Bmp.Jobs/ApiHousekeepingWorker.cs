using Bmp.Application.Abstractions;

namespace Bmp.Jobs;

/// <summary>Once a day: drop idempotency keys older than a day and refresh tokens that are long finished. Both only ever delete old rows, so a repeat or overlap is harmless.</summary>
internal sealed class ApiHousekeepingWorker(IServiceScopeFactory scopes, ILogger<ApiHousekeepingWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var keys = await scope.ServiceProvider.GetRequiredService<IdempotencyCleanupJob>().RunAsync(stoppingToken);
                var tokens = await scope.ServiceProvider.GetRequiredService<RefreshTokenCleanupJob>().RunAsync(stoppingToken);
                if (keys + tokens > 0)
                {
                    logger.LogInformation("API housekeeping: {Keys} idempotency keys and {Tokens} refresh tokens removed", keys, tokens);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "API housekeeping failed and will run again at the next interval");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
