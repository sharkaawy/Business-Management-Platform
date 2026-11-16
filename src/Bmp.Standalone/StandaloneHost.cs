using System.Diagnostics;
using Bmp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace Bmp.Standalone;

internal static class StandaloneHost
{
    public const string AuthScheme = "BmpSmart";

    /// <summary>The API host's addresses. Everything else is a screen.</summary>
    public static bool IsApi(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/webhooks") || path.StartsWithSegments("/openapi");

    /// <summary>Creates the database if it is missing and brings it to the current version. False, with a plain message, when the server cannot be reached.</summary>
    public static async Task<bool> PrepareDatabaseAsync(WebApplication app)
    {
        try
        {
            await app.Services.MigrateAsync();
            return true;
        }
        catch (Exception ex)
        {
            app.Logger.LogCritical(ex, "The database could not be prepared.");
            Console.Error.WriteLine();
            Console.Error.WriteLine("BMP: the database could not be prepared with the connection string in bmp.settings.json.");
            Console.Error.WriteLine("     Check that SQL Server is running and that the account may create a database. Detail:");
            foreach (var message in Chain(ex).Select(e => e.Message).Where(m => !string.IsNullOrWhiteSpace(m) && m != "Success").Distinct())
            {
                Console.Error.WriteLine("     " + message.ReplaceLineEndings(" "));
            }

            return false;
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
