using System.Diagnostics;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace Bmp.Standalone;

internal static class StandaloneHost
{
    public const string AuthScheme = "BmpSmart";

    /// <summary>The name of the Windows service the installer creates.</summary>
    public const string ServiceName = "BMP";

    /// <summary>True when the host failed to start because <see cref="StartupService"/> gave up (the exception may arrive wrapped).</summary>
    public static bool IsStartupFailure(Exception ex) => ex switch
    {
        StartupFailedException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsStartupFailure),
        _ => ex.InnerException is { } inner && IsStartupFailure(inner),
    };

    /// <summary>The API host's addresses. Everything else is a screen.</summary>
    public static bool IsApi(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/webhooks") || path.StartsWithSegments("/openapi");

    /// <summary>Says plainly, on the console, why the database could not be prepared (the log has the full exception).</summary>
    public static void ReportDatabaseFailure(Exception ex, string? dataDirectory = null)
    {
        var details = Chain(ex).Select(e => e.Message).Where(m => !string.IsNullOrWhiteSpace(m) && m != "Success").Distinct().ToList();
        var lines = new List<string>
        {
            "BMP: the database could not be prepared with the connection string in bmp.settings.json.",
            "     Check that SQL Server is running and that the account may create a database. Detail:",
        };
        lines.AddRange(details.Select(m => "     " + m.ReplaceLineEndings(" ")));
        if (Hint(details) is { } hint)
        {
            lines.Add(string.Empty);
            lines.Add("     " + hint);
        }

        Console.Error.WriteLine();
        foreach (var line in lines)
        {
            Console.Error.WriteLine(line);
        }

        WriteStartupError(dataDirectory, lines);
    }

    /// <summary>What a person should do about the usual causes, in words, so the service log and <c>startup-error.txt</c> say more than a SQL error number.</summary>
    private static string? Hint(IReadOnlyList<string> details)
    {
        var text = string.Join(' ', details);
        if (text.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return "The database already exists, but the account BMP runs as cannot open it. Give that account (NT AUTHORITY\\SYSTEM for the service) access to it: "
                 + "USE [database]; CREATE USER [NT AUTHORITY\\SYSTEM] FOR LOGIN [NT AUTHORITY\\SYSTEM]; ALTER ROLE db_owner ADD MEMBER [NT AUTHORITY\\SYSTEM]; "
                 + "or give BMP another database name in bmp.settings.json; then restart the service (Restart-Service BMP).";
        }

        if (text.Contains("Login failed", StringComparison.OrdinalIgnoreCase) || text.Contains("permission", StringComparison.OrdinalIgnoreCase))
        {
            return "SQL Server refused the account BMP runs as. Give it a login that may create the database (for the service: CREATE LOGIN [NT AUTHORITY\\SYSTEM] FROM WINDOWS; "
                 + "ALTER SERVER ROLE dbcreator ADD MEMBER [NT AUTHORITY\\SYSTEM];) or use a SQL Server login in bmp.settings.json; then restart the service.";
        }

        if (text.Contains("network-related", StringComparison.OrdinalIgnoreCase) || text.Contains("server was not found", StringComparison.OrdinalIgnoreCase))
        {
            return "SQL Server was not reached: check the server name in bmp.settings.json (for example .\\SQLEXPRESS) and that the SQL Server service is running.";
        }

        return null;
    }

    /// <summary>A service has no console: the reason is also left in a file the person installing can open (the installer opens it when the site does not come up).</summary>
    private static void WriteStartupError(string? dataDirectory, IEnumerable<string> lines)
    {
        if (dataDirectory is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(dataDirectory);
            File.WriteAllLines(Path.Combine(dataDirectory, "startup-error.txt"), lines);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static void ClearStartupError(string dataDirectory)
    {
        try
        {
            File.Delete(Path.Combine(dataDirectory, "startup-error.txt"));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static IEnumerable<Exception> Chain(Exception ex)
    {
        for (var current = (Exception?)ex; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    /// <summary>Prints where to go once the server is listening, and opens the browser when somebody is sitting at the machine.</summary>
    public static void AnnounceWhenStarted(WebApplication app, string dataDirectory)
    {
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses
                .Select(a => a.Replace("0.0.0.0", "localhost", StringComparison.Ordinal).Replace("[::]", "localhost", StringComparison.Ordinal)).FirstOrDefault() ?? "http://localhost:5080";
            Console.WriteLine();
            Console.WriteLine($"  BMP is running ({app.Configuration["Standalone:Mode"]} mode):  " + url);
            if (app.Configuration.GetValue("OpenApi:Enabled", true))
            {
                Console.WriteLine("  API reference:   " + url + "/openapi/v1.json");
            }

            Console.WriteLine("  Accounts:        " + Path.Combine(dataDirectory, "ACCOUNTS.txt"));
            Console.WriteLine("  Stop with Ctrl+C.");
            Console.WriteLine();

            if (app.Configuration.GetValue("Standalone:OpenBrowser", true) && Environment.UserInteractive && !WindowsServiceHelpers.IsWindowsService())
            {
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    app.Logger.LogInformation(ex, "The browser could not be opened; browse to {Url}.", url);
                }
            }
        });
    }
}

/// <summary>The database could not be prepared and nobody is waiting for it: the program ends with exit code 3.</summary>
internal sealed class StartupFailedException(Exception inner) : Exception("The database could not be prepared.", inner);

internal sealed record StartupOptions(string DataDirectory);

/// <summary>
/// First thing the host does, before the background jobs and before the server listens: create or upgrade the database, the platform
/// administrator, and the demonstration companies. Run by the host, not by <c>Program</c>, so that when the program is a Windows service
/// the service is already reported as running (Windows gives a service 30 seconds to say so, and the first start takes longer than that).
/// As a service it keeps trying every ten seconds, because SQL Server may still be starting when the machine boots; at a console it stops with a clear message.
/// </summary>
internal sealed class StartupService(IServiceProvider services, IConfiguration configuration, StartupOptions options, ILogger<StartupService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var asService = WindowsServiceHelpers.IsWindowsService();
        while (true)
        {
            try
            {
                await services.MigrateAsync();
                await RollOutHrAsync(services, cancellationToken);
                await services.SeedPlatformAdminAsync(configuration);
                await DemoData.SeedAsync(services, configuration, options.DataDirectory);
                StandaloneHost.ClearStartupError(options.DataDirectory);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Windows asked the service to stop (upgrade, uninstall, shutdown) while it was still waiting for the database.
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogCritical(ex, "The database could not be prepared.");
                StandaloneHost.ReportDatabaseFailure(ex, options.DataDirectory);
                if (!asService)
                {
                    throw new StartupFailedException(ex);
                }

                logger.LogWarning("The database will be tried again in 10 seconds.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Companies that existed before the HR section get its module, permissions and defaults.</summary>
    private static async Task RollOutHrAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<Bmp.Application.Hr.HrRollout>().RunAsync(cancellationToken);
    }
}
