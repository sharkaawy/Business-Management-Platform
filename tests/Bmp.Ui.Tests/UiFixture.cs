using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Playwright;

namespace Bmp.Ui.Tests;

/// <summary>What the machine running the tests offers: a Chromium to drive. In CI <c>BMP_UI_REQUIRED=1</c> turns a missing browser into a failure.</summary>
public static class UiEnvironment
{
    public static bool Required => Environment.GetEnvironmentVariable("BMP_UI_REQUIRED") == "1";

    /// <summary>A browser the tests can start: a path given by <c>BMP_UI_CHROMIUM</c>, the one the sandbox ships, or Playwright's own download.</summary>
    public static string? ChromiumPath()
    {
        var given = Environment.GetEnvironmentVariable("BMP_UI_CHROMIUM");
        if (!string.IsNullOrWhiteSpace(given) && File.Exists(given))
        {
            return given;
        }

        return File.Exists("/opt/pw-browsers/chromium") ? "/opt/pw-browsers/chromium" : null;
    }

    public static bool Available =>
        ChromiumPath() is not null
        || (Directory.Exists(Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "ms-playwright"))
            && Directory.EnumerateDirectories(Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "ms-playwright"), "chromium*").Any());
}

/// <summary>A test that needs a browser: skipped where there is none, unless the run says a browser is required.</summary>
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        if (!UiEnvironment.Available && !UiEnvironment.Required)
        {
            Skip = "No Chromium on this machine (set BMP_UI_CHROMIUM, or run 'playwright install chromium').";
        }
    }
}

/// <summary>
/// The single-machine host started as its own process (a browser needs a real port), on a database of its own filled with the demonstration
/// company, plus one shared Chromium. Needs SQL Server: <c>BMP_TEST_SQL</c> or the local default instance.
/// </summary>
public sealed class UiFixture : IAsyncLifetime
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "bmp-ui-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _database = "BMP_Ui_Test_" + Guid.NewGuid().ToString("N");
    private string _master = string.Empty;
    private Process? _host;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public string BaseUrl { get; private set; } = string.Empty;

    public string Password => Secret("Demo:Password");

    public string Secret(string key) => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(_data, "machine-secrets.json")))![key];

    public async Task InitializeAsync()
    {
        if (!UiEnvironment.Available)
        {
            return; // the tests are skipped
        }

        var sql = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BMP_TEST_SQL") ?? "Server=.;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True");
        _master = sql.ConnectionString;
        sql.InitialCatalog = _database;

        var port = FreePort();
        BaseUrl = $"http://127.0.0.1:{port}";
        var dll = HostAssembly();
        var start = new ProcessStartInfo("dotnet", $"\"{dll}\"")
        {
            WorkingDirectory = Path.GetDirectoryName(dll)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["ConnectionStrings__DefaultConnection"] = sql.ConnectionString;
        start.Environment["Standalone__DataDirectory"] = _data;
        start.Environment["Standalone__OpenBrowser"] = "false";
        start.Environment["Standalone__SeedDemoData"] = "true";
        start.Environment["Backup__Daily"] = "false";
        start.Environment["Kestrel__Endpoints__Http__Url"] = BaseUrl;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        _host = Process.Start(start)!;
        var log = new System.Text.StringBuilder();
        _host.OutputDataReceived += (_, e) => log.AppendLine(e.Data);
        _host.ErrorDataReceived += (_, e) => log.AppendLine(e.Data);
        _host.BeginOutputReadLine();
        _host.BeginErrorReadLine();

        using var http = new HttpClient();
        var deadline = DateTime.UtcNow.AddMinutes(4);
        while (DateTime.UtcNow < deadline)
        {
            if (_host.HasExited)
            {
                throw new InvalidOperationException("BMP stopped while starting:\n" + log);
            }

            try
            {
                if ((await http.GetAsync(BaseUrl + "/health/ready")).StatusCode == HttpStatusCode.OK)
                {
                    break;
                }
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(1000);
        }

        if (DateTime.UtcNow >= deadline)
        {
            throw new TimeoutException("BMP did not answer in four minutes:\n" + log);
        }

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { ExecutablePath = UiEnvironment.ChromiumPath(), Args = ["--no-sandbox"] });
    }

    /// <summary>A fresh browser context (own cookies) signed in as the member, in Arabic, on a desktop or a phone screen.</summary>
    public async Task<IPage> SignedInAsync(string email, bool phone = false, string? password = null)
    {
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            Locale = "ar",
            ViewportSize = phone ? new ViewportSize { Width = 390, Height = 800 } : new ViewportSize { Width = 1366, Height = 800 },
            IsMobile = phone,
            HasTouch = phone,
        });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(20000);
        await page.GotoAsync(BaseUrl + "/Account/Login");
        await page.FillAsync("#Input_Email", email);
        await page.FillAsync("#Input_Password", password ?? Password);
        await Task.WhenAll(page.WaitForURLAsync(u => !u.Contains("/Account/Login", StringComparison.Ordinal)), page.ClickAsync("form button[type=submit].btn-primary"));
        return page;
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.CloseAsync();
        }

        _playwright?.Dispose();
        if (_host is { HasExited: false })
        {
            _host.Kill(entireProcessTree: true);
            await _host.WaitForExitAsync();
        }

        _host?.Dispose();
        if (_master.Length > 0)
        {
            await using var connection = new SqlConnection(_master);
            await connection.OpenAsync();
            await using var drop = connection.CreateCommand();
            drop.CommandText = $"IF DB_ID('{_database}') IS NOT NULL BEGIN ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; END";
            await drop.ExecuteNonQueryAsync();
        }

        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>The built host beside this test project's configuration: tests/Bmp.Ui.Tests/bin/Release/net10.0 leads to src/Bmp.Standalone/bin/Release/net10.0.</summary>
    private static string HostAssembly()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var framework = output.Name;
        var configuration = output.Parent!.Name;
        var root = output.Parent.Parent!.Parent!.Parent!.Parent!.FullName;
        var dll = Path.Combine(root, "src", "Bmp.Standalone", "bin", configuration, framework, "Bmp.Standalone.dll");
        return File.Exists(dll) ? dll : throw new FileNotFoundException("The built host was not found.", dll);
    }
}

[CollectionDefinition("ui")]
public sealed class UiCollection : ICollectionFixture<UiFixture>;
