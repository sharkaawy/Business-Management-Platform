using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Infrastructure.Persistence;

public static class DevelopmentDatabase
{
    /// <summary>
    /// Applies pending migrations at startup. The Web host calls it in Development only; production and staging apply
    /// migrations as a deliberate deployment step.
    /// </summary>
    public static async Task MigrateAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }
}
