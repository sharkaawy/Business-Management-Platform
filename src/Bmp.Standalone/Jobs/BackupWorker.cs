using Bmp.Application.Abstractions;

namespace Bmp.Jobs;

/// <summary>
/// Once a day (and a minute after the program starts, when the newest daily copy is more than a day old): a backup, so that a machine or a
/// web-host account that is only looked at now and then still has a recent copy. <c>Backup:Daily=false</c> turns it off. Old daily copies
/// beyond <c>Backup:KeepDaily</c> (14) are removed by the backup service.
/// </summary>
internal sealed class BackupWorker(IServiceProvider services, IConfiguration configuration, IClock clock, ILogger<BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(configuration["Backup:Daily"], "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
            do
            {
                try
                {
                    var backups = services.GetRequiredService<IBackupService>();
                    var newest = backups.List().Where(b => b.Kind == "daily").Select(b => (DateTime?)b.CreatedAtUtc).FirstOrDefault();
                    if (newest is null || clock.UtcNow.UtcDateTime - newest.Value >= TimeSpan.FromHours(23))
                    {
                        await backups.CreateAsync("daily", stoppingToken);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The daily backup failed and will be tried again in an hour");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // the program is stopping
        }
    }
}
