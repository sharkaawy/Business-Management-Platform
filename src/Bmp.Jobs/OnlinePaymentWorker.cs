using Bmp.Application.Finance;

namespace Bmp.Jobs;

/// <summary>
/// OPY-6, OPY-7. Every 15 minutes: apply webhooks that were held for an Activity that is active again, then settle online payments that
/// stayed pending past their window. Both steps are idempotent, so a repeated or overlapping run changes nothing twice.
/// </summary>
internal sealed class OnlinePaymentWorker(IServiceScopeFactory scopes, ILogger<OnlinePaymentWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<OnlinePaymentExpiryJob>().RunAsync(stoppingToken);
                if (result.Examined > 0)
                {
                    logger.LogInformation("Online payments: {Examined} examined, {Paid} paid, {Expired} expired, {Pending} still pending", result.Examined, result.Paid, result.Expired, result.StillPending);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The online payment job failed and will run again at the next interval");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
