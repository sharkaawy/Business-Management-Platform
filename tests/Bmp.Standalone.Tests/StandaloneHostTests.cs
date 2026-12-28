using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bmp.Standalone.Tests;

/// <summary>
/// The single-machine host: the screens, the API and the background jobs in one process, on a database of its own that is
/// created, filled with the demonstration company, and dropped again. Needs SQL Server: <c>BMP_TEST_SQL</c> or the local default instance.
/// </summary>
public class StandaloneHostFixture : IAsyncLifetime
{
    private static readonly string[] Variables =
        ["ConnectionStrings__DefaultConnection", "Standalone__DataDirectory", "Standalone__OpenBrowser", "Standalone__SeedDemoData", "Standalone__Mode", "Backup__Daily"];

    private readonly Dictionary<string, string?> _saved = [];
    private string _database = string.Empty;
    private string _master = string.Empty;

    /// <summary>Empty: the host decides (Local on a machine that is not IIS). "Hosted": as on a web host.</summary>
    protected virtual string Mode => string.Empty;

    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "bmp-standalone-tests-" + Guid.NewGuid().ToString("N"));

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public Task InitializeAsync()
    {
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BMP_TEST_SQL") ?? "Server=.;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True");
        _master = builder.ConnectionString;
        _database = "BMP_Standalone_Test_" + Guid.NewGuid().ToString("N");
        builder.InitialCatalog = _database;

        // The host reads its settings the way a machine would give them: from variables.
        foreach (var name in Variables)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
        }

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", builder.ConnectionString);
        Environment.SetEnvironmentVariable("Standalone__DataDirectory", DataDirectory);
        Environment.SetEnvironmentVariable("Standalone__OpenBrowser", "false");
        Environment.SetEnvironmentVariable("Standalone__SeedDemoData", "true");
        Environment.SetEnvironmentVariable("Backup__Daily", "false"); // the tests make their own backups
        Environment.SetEnvironmentVariable("Standalone__Mode", Mode.Length == 0 ? null : Mode);

        Factory = new WebApplicationFactory<Program>();
        _ = Factory.Server; // starts the host: it migrates and prepares the demonstration company before it answers
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        await using var connection = new SqlConnection(_master);
        await connection.OpenAsync();
        await using var drop = connection.CreateCommand();
        drop.CommandText = $"IF DB_ID('{_database}') IS NOT NULL BEGIN ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; END";
        await drop.ExecuteNonQueryAsync();

        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }

    /// <summary>A secret the host generated on this machine (the demonstration password, the platform admin's).</summary>
    public string Secret(string key) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(DataDirectory, "machine-secrets.json")))![key];
}

[Collection("Standalone host")] // the tests set process-wide variables, so they run one class at a time
public sealed partial class StandaloneHostTests(StandaloneHostFixture fixture) : IClassFixture<StandaloneHostFixture>
{
    private HttpClient Client() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> TokenAsync(string email, string? password = null)
    {
        var response = await Client().PostAsJsonAsync("/api/v1/auth/token", new { email, password = password ?? fixture.Secret("Demo:Password") });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    private async Task<HttpResponseMessage> ApiGetAsync(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await Client().SendAsync(request);
    }

    [Fact]
    public async Task One_process_answers_the_health_check_the_api_reference_and_a_page_in_Arabic()
    {
        var client = Client();

        (await client.GetStringAsync("/health/ready")).ShouldBe("Healthy");
        (await client.GetAsync("/openapi/v1.json")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Arabic is the default language, and its texts are found: the copied screens look them up by the Bmp.Web namespace.
        var login = WebUtility.HtmlDecode(await client.GetStringAsync("/Account/Login")); // the markup writes Arabic as character references
        login.ShouldContain("تسجيل الدخول");
    }

    [Fact]
    public async Task A_screen_sends_a_stranger_to_the_sign_in_page_while_the_api_answers_401_as_a_problem()
    {
        var client = Client();

        var screen = await client.GetAsync("/Admin");
        screen.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        screen.Headers.Location!.ToString().ShouldContain("/Account/Login");

        var api = await client.GetAsync("/api/v1/me");
        api.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        api.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        api.Headers.Contains("Location").ShouldBeFalse();
    }

    [Fact]
    public async Task The_api_side_keeps_the_api_headers_and_the_screens_keep_theirs()
    {
        var client = Client();

        var api = await client.GetAsync("/api/v1/me");
        api.Headers.GetValues("Cache-Control").ShouldContain("no-store");
        api.Headers.GetValues("Content-Security-Policy").Single().ShouldBe("default-src 'none'; frame-ancestors 'none'");

        var screen = await client.GetAsync("/Account/Login");
        screen.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("nonce-");
        screen.Headers.GetValues("X-Frame-Options").ShouldContain("DENY");
    }

    [Fact]
    public async Task A_member_signs_in_to_the_screens_with_a_cookie_and_sees_the_company()
    {
        var client = Client();
        var page = await client.GetStringAsync("/Account/Login");
        var token = RequestVerificationToken().Match(page).Groups[1].Value;
        token.ShouldNotBeEmpty();

        var signIn = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = "owner@alnoor.demo",
            ["Input.Password"] = fixture.Secret("Demo:Password"),
            ["__RequestVerificationToken"] = token,
        }));
        signIn.StatusCode.ShouldBe(HttpStatusCode.Redirect, await signIn.Content.ReadAsStringAsync());
        AuthCookie(signIn).ShouldNotContain("secure", Case.Insensitive); // plain HTTP on this machine

        var home = await client.GetStringAsync("/");
        home.ShouldContain("Al Noor Trading");
        (await client.GetAsync("/Sales/Invoices")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private async Task<string> PostFormAsync(HttpClient client, string path, Dictionary<string, string> fields)
    {
        var token = RequestVerificationToken().Match(await client.GetStringAsync(path)).Groups[1].Value;
        fields["__RequestVerificationToken"] = token;
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        return response.Headers.Location!.OriginalString;
    }

    [Fact]
    public async Task A_new_account_starts_with_an_approved_business_to_edit_instead_of_an_empty_page()
    {
        var client = Client();
        await PostFormAsync(client, "/Account/Register", new()
        {
            ["Input.FullName"] = "Salim Test",
            ["Input.Email"] = "salim." + Guid.NewGuid().ToString("N")[..6] + "@example.test",
            ["Input.Password"] = "Passw0rd!Test1",
        });

        var activities = await client.GetStringAsync("/Activities?choose=true");
        activities.ShouldContain("My business");
        activities.ShouldContain("Active");
        activities.ShouldNotContain("PendingApproval"); // nobody has to approve it on this machine

        (await client.GetAsync("/Sales/Invoices")).StatusCode.ShouldBe(HttpStatusCode.OK); // it can work at once
    }

    [Fact]
    public async Task A_business_added_later_is_approved_at_once_on_this_machine()
    {
        var client = Client();
        await PostFormAsync(client, "/Account/Register", new()
        {
            ["Input.FullName"] = "Huda Test",
            ["Input.Email"] = "huda." + Guid.NewGuid().ToString("N")[..6] + "@example.test",
            ["Input.Password"] = "Passw0rd!Test1",
        });

        await PostFormAsync(client, "/Activities/Create", new()
        {
            ["Input.Name"] = "Second Branch Trading",
            ["Input.RegistrationNumber"] = "REG-" + Guid.NewGuid().ToString("N")[..8],
            ["Input.CountryCode"] = "OM",
        });

        var activities = await client.GetStringAsync("/Activities?choose=true");
        activities.ShouldContain("Second Branch Trading");
        activities.ShouldNotContain("PendingApproval");
    }

    [Fact]
    public async Task A_member_inside_a_business_goes_from_the_Activities_page_straight_to_the_dashboard()
    {
        var client = Client();
        await PostFormAsync(client, "/Account/Register", new()
        {
            ["Input.FullName"] = "Shortcut Test",
            ["Input.Email"] = "shortcut." + Guid.NewGuid().ToString("N")[..6] + "@example.test",
            ["Input.Password"] = "Passw0rd!Test1",
        });

        var shortcut = await client.GetAsync("/Activities");
        shortcut.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        shortcut.Headers.Location!.OriginalString.ShouldBe("/");

        // the "switch Activity" links still show the list
        (await client.GetAsync("/Activities?choose=true")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sample_data_gives_the_current_business_at_least_twenty_records_of_every_service()
    {
        var client = Client();
        await PostFormAsync(client, "/Account/Register", new()
        {
            ["Input.FullName"] = "Sample Test",
            ["Input.Email"] = "sample." + Guid.NewGuid().ToString("N")[..6] + "@example.test",
            ["Input.Password"] = "Passw0rd!Test1",
        });

        var token = RequestVerificationToken().Match(await client.GetStringAsync("/Settings/SampleData")).Groups[1].Value;
        var response = await client.PostAsync("/Settings/SampleData", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        var page = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, page);
        var alerts = string.Join(" | ", Regex.Matches(page, @"role=""alert"">([^<]*)").Select(m => m.Groups[1].Value.Trim()));
        page.ShouldContain("alert alert-success", customMessage: "alerts: " + alerts); // the page is in Arabic by default

        var counts = Regex.Matches(page, @"<td>([^<]+)</td><td class=""text-end"">(\d+)</td>").ToDictionary(m => WebUtility.HtmlDecode(m.Groups[1].Value), m => int.Parse(m.Groups[2].Value));
        Console.WriteLine("SAMPLE COUNTS: " + string.Join(", ", counts.Select(c => $"{c.Key}={c.Value}")));
        string[] services = // the Arabic names the page shows
        [
            "الفئات", "الوحدات", "الفروع", "المستودعات", "المنتجات", "العملاء", "الموردون", "الحسابات النقدية والبنكية", "تصنيفات المصروفات", "تصنيفات الإيرادات",
            "أوامر الشراء", "فواتير الشراء", "مدفوعات الموردين", "فواتير البيع", "سندات قبض العملاء", "مرتجعات المبيعات", "الإشعارات الدائنة", "مرتجعات المشتريات",
            "المصروفات", "الإيرادات", "التحويلات", "تسويات المخزون", "جرد المخزون",
        ];
        foreach (var service in services)
        {
            counts.GetValueOrDefault(service).ShouldBeGreaterThanOrEqualTo(20, service + " in " + string.Join(", ", counts.Select(c => $"{c.Key}={c.Value}")));
        }

        // Human resources: a staff, leave, a fortnight of attendance and last month's payroll, paid.
        counts.GetValueOrDefault("الموظفون").ShouldBeGreaterThanOrEqualTo(10);
        counts.GetValueOrDefault("طلبات الإجازة").ShouldBeGreaterThanOrEqualTo(5);
        counts.GetValueOrDefault("سجلات الحضور").ShouldBeGreaterThanOrEqualTo(20);
        counts.GetValueOrDefault("مسيرات الرواتب").ShouldBe(1);

        // Loading it twice is refused, not doubled.
        (await client.GetStringAsync("/Settings/SampleData")).ShouldContain("alert alert-info");

        // The page is in Arabic by default: statuses and kinds are words in Arabic, not the English names of the enum values.
        var orders = WebUtility.HtmlDecode(await client.GetStringAsync("/Purchasing/Orders"));
        orders.ShouldContain("معتمد");
        orders.ShouldNotContain(">Approved<");
        orders.ShouldNotContain(">PartiallyReceived<");
        var invoices = WebUtility.HtmlDecode(await client.GetStringAsync("/Sales/Invoices"));
        invoices.ShouldNotContain(">PartiallyPaid<");
        invoices.ShouldContain("مدفوعة");
    }

    [Fact]
    public async Task Each_role_of_the_demonstration_company_sees_what_it_may_see_through_the_api()
    {
        var owner = await TokenAsync("owner@alnoor.demo");
        var invoices = await ApiGetAsync("/api/v1/sales-invoices", owner);
        invoices.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await invoices.Content.ReadAsStringAsync()).ShouldContain("INV-"); // issued, part-paid and paid invoices are there

        var products = await ApiGetAsync("/api/v1/products", owner);
        (await products.Content.ReadAsStringAsync()).ShouldContain("LAP-001");

        var storekeeper = await TokenAsync("storekeeper@alnoor.demo");
        (await ApiGetAsync("/api/v1/products", storekeeper)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiGetAsync("/api/v1/customers", storekeeper)).StatusCode.ShouldBe(HttpStatusCode.Forbidden); // a storekeeper sees stock, not money

        var admin = await TokenAsync("admin@bmp.local", fixture.Secret("PlatformAdmin:Password"));
        (await ApiGetAsync("/api/v1/me", admin)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_print_shop_company_has_its_own_catalogue_customers_and_jobs_apart_from_the_trader()
    {
        var owner = await TokenAsync("owner@shukr.demo");

        var products = await (await ApiGetAsync("/api/v1/products", owner)).Content.ReadAsStringAsync();
        products.ShouldContain("CPY-BW-A4"); // photocopying
        products.ShouldContain("OFF-FLY-A5"); // offset
        products.ShouldContain("LRG-FLEX"); // large format
        products.ShouldContain("MAT-A4-80"); // paper held in stock
        products.ShouldNotContain("LAP-001"); // the other company's laptops are not here

        var invoices = await (await ApiGetAsync("/api/v1/sales-invoices", owner)).Content.ReadAsStringAsync();
        invoices.ShouldContain("INV-");
        (await (await ApiGetAsync("/api/v1/customers", owner)).Content.ReadAsStringAsync()).ShouldContain("Muscat Medical Center");

        var trader = await TokenAsync("owner@alnoor.demo");
        (await (await ApiGetAsync("/api/v1/products", trader)).Content.ReadAsStringAsync()).ShouldNotContain("CPY-BW-A4");

        (await TokenAsync("storekeeper@shukr.demo")).ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void The_two_background_jobs_run_inside_the_same_host()
    {
        var jobs = fixture.Factory.Services.GetServices<IHostedService>().Select(s => s.GetType().Name).ToList();

        jobs.ShouldContain("OnlinePaymentWorker");
        jobs.ShouldContain("ApiHousekeepingWorker");
    }

    [Fact]
    public void The_first_start_leaves_the_accounts_file_beside_the_data()
    {
        var accounts = File.ReadAllText(Path.Combine(fixture.DataDirectory, "ACCOUNTS.txt"));

        accounts.ShouldContain("owner@alnoor.demo");
        accounts.ShouldContain(fixture.Secret("Demo:Password"));
        accounts.ShouldContain("admin@bmp.local");
        accounts.ShouldContain("owner@shukr.demo");
        accounts.ShouldContain("شكر مطبوعات");
    }

    internal static string AuthCookie(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("bmp.auth=", StringComparison.Ordinal));

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex RequestVerificationToken();
}
