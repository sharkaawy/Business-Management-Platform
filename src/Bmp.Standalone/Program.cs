using Bmp.Api;
using Bmp.Application;
using Bmp.Application.Authorization;
using Bmp.Infrastructure;
using Bmp.Infrastructure.Health;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Logging;
using Bmp.Infrastructure.Persistence;
using Bmp.Standalone;
using Bmp.Web;
using Bmp.Web.Localization;
using Bmp.Web.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;

// BMP Standalone: the web screens (Bmp.Web), the API (Bmp.Api) and the background jobs (Bmp.Jobs) of the three production hosts
// in ONE process, for a single machine. The business engine (Domain, Application, Infrastructure) is the same code as in production.
var builder = WebApplication.CreateBuilder(args);
var dataDirectory = StandaloneBootstrap.AddLocalSettings(builder);

if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("DefaultConnection")))
{
    const string NoDatabase = "BMP: no database is configured. Open bmp.settings.json beside this program (copy bmp.settings.example.json) and set ConnectionStrings:DefaultConnection. "
        + "From Visual Studio, appsettings.Development.json supplies one (LocalDB) when ASPNETCORE_ENVIRONMENT is Development.";
    Console.Error.WriteLine(NoDatabase);
    File.AppendAllText(Path.Combine(dataDirectory, "startup-error.txt"), NoDatabase + Environment.NewLine); // a service has no console to read
    System.Diagnostics.Debug.WriteLine(NoDatabase); // the Output window of a debugger, where a console that closes at once cannot be read
    return 2;
}

// Registered before anything else that is hosted (the data protection key ring reads the database when the host starts), because the host
// starts hosted services in registration order and the database has to be ready for all of them.
builder.Services.AddSingleton(new StartupOptions(dataDirectory));
builder.Services.AddSingleton<ActivityAutoSetup>();
builder.Services.AddScoped<SampleDataBuilder>();
builder.Services.AddHostedService<StartupService>();

builder.AddBmpLogging("standalone");
builder.Services.AddBmpHealthChecks();
builder.Host.UseWindowsService(options => options.ServiceName = StandaloneHost.ServiceName); // does nothing unless Windows started it as a service

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/Activities");
    options.Conventions.AuthorizeFolder("/Admin", PolicyNames.PlatformAdmin);
    options.Conventions.AuthorizeFolder("/Users", PolicyNames.Permission(Permissions.Users.View));
    options.Conventions.AuthorizeFolder("/Roles", PolicyNames.Permission(Permissions.Roles.View));
    options.Conventions.AuthorizeFolder("/Audit", PolicyNames.Permission(Permissions.Audit.View));
    options.Conventions.AuthorizeFolder("/Branches", PolicyNames.Permission(Permissions.Branches.View));
    options.Conventions.AuthorizeFolder("/Warehouses", PolicyNames.Permission(Permissions.Warehouses.View));
    options.Conventions.AuthorizePage("/Catalog/Units", PolicyNames.Permission(Permissions.Products.View));
    options.Conventions.AuthorizePage("/Catalog/Categories", PolicyNames.Permission(Permissions.Products.View));
    options.Conventions.AuthorizePage("/Catalog/Taxes", PolicyNames.Permission(Permissions.Taxes.View));
    options.Conventions.AuthorizeFolder("/Products", PolicyNames.Permission(Permissions.Products.View));
    options.Conventions.AuthorizeFolder("/Attachments");
    options.Conventions.AuthorizeFolder("/Settings", PolicyNames.Permission(Permissions.Settings.View));
    options.Conventions.AuthorizeFolder("/Inventory", PolicyNames.Permission(Permissions.Inventory.View));
    options.Conventions.AuthorizePage("/Inventory/Valuation", PolicyNames.Permission(Permissions.Inventory.ViewValuation));
    options.Conventions.AuthorizePage("/Inventory/Reconcile", PolicyNames.Permission(Permissions.Inventory.ViewValuation));
    options.Conventions.AuthorizePage("/Inventory/OpeningBalance", PolicyNames.Permission(Permissions.Inventory.OpeningBalance));
    options.Conventions.AuthorizeFolder("/Purchasing/Orders", PolicyNames.Permission(Permissions.PurchaseOrders.View));
    options.Conventions.AuthorizeFolder("/Purchasing/Invoices", PolicyNames.Permission(Permissions.PurchaseInvoices.View));
    options.Conventions.AuthorizeFolder("/Purchasing/Returns", PolicyNames.Permission(Permissions.PurchaseInvoices.View));
    options.Conventions.AuthorizeFolder("/Sales/Invoices", PolicyNames.Permission(Permissions.Invoices.View));
    options.Conventions.AuthorizeFolder("/Sales/Returns", PolicyNames.Permission(Permissions.Invoices.View));
    options.Conventions.AuthorizeFolder("/Sales/CreditNotes", PolicyNames.Permission(Permissions.CreditNotes.View));
    options.Conventions.AuthorizeFolder("/Finance/Payments", PolicyNames.Permission(Permissions.Payments.View));
    options.Conventions.AuthorizeFolder("/Finance/Accounts", PolicyNames.Permission(Permissions.Accounts.View));
    options.Conventions.AuthorizeFolder("/Finance/Gateways", PolicyNames.Permission(Permissions.OnlinePayments.ManageGateway));
    options.Conventions.AuthorizeFolder("/Pay", PolicyNames.Permission(Permissions.OnlinePayments.Initiate));
    options.Conventions.AuthorizePage("/Finance/Reports/Ageing", PolicyNames.Permission(Permissions.Reports.Finance));
    options.Conventions.AuthorizePage("/Finance/Reports/CashBook", PolicyNames.Permission(Permissions.Reports.Finance));
    options.Conventions.AuthorizePage("/Finance/Reports/Tax", PolicyNames.Permission(Permissions.Reports.Tax));
    options.Conventions.AuthorizeFolder("/Finance/Expenses", PolicyNames.Permission(Permissions.Expenses.View));
    options.Conventions.AuthorizeFolder("/Finance/Income", PolicyNames.Permission(Permissions.Income.View));
    options.Conventions.AuthorizeFolder("/Finance/Categories", PolicyNames.Permission(Permissions.Expenses.View));
    options.Conventions.AuthorizeFolder("/Customers", PolicyNames.Permission(Permissions.Customers.View));
    options.Conventions.AuthorizeFolder("/Suppliers", PolicyNames.Permission(Permissions.Suppliers.View));
    options.Conventions.AuthorizePage("/Invitations/Accept");
    options.Conventions.AuthorizePage("/Account/Logout");
})
    .AddDataAnnotationsLocalization(options => options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddApplication().AddInfrastructure(builder.Configuration).AddBmpAuthentication(builder.Configuration).AddBmpTokens(builder.Configuration);
builder.Services.AddBmpBearerAuthentication(requireHttps: false);
builder.Services.AddBmpApi(builder.Configuration, builder.Environment);

// The web screens sign in with a cookie and the API with a bearer token. One policy scheme picks by address, so each side keeps its own rules.
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = StandaloneHost.AuthScheme;
        options.DefaultAuthenticateScheme = StandaloneHost.AuthScheme;
        options.DefaultChallengeScheme = StandaloneHost.AuthScheme;
        options.DefaultForbidScheme = StandaloneHost.AuthScheme;
    })
    .AddPolicyScheme(StandaloneHost.AuthScheme, "Cookie for the screens, bearer token for the API", options =>
        options.ForwardDefaultSelector = context => StandaloneHost.IsApi(context.Request.Path) ? JwtBearerDefaults.AuthenticationScheme : IdentityConstants.ApplicationScheme);

builder.Services.AddHostedService<Bmp.Jobs.OnlinePaymentWorker>();
builder.Services.AddHostedService<Bmp.Jobs.ApiHousekeepingWorker>();
builder.Services.AddHostedService<Bmp.Jobs.BackupWorker>();

var app = builder.Build();

// Behind a proxy that is not IIS in-process (nginx, a Plesk reverse proxy) the caller's address and scheme are in the X-Forwarded headers.
// Only the proxies named in Forwarded:KnownProxies are believed (the options are set up by AddBmpApi), exactly as in the API host.
if (app.Configuration.GetValue<bool>("Forwarded:Enabled"))
{
    app.UseForwardedHeaders();
}

// The API side answers as the API host does: problem details, no caching, a closed content policy.
app.UseWhen(context => StandaloneHost.IsApi(context.Request.Path), api =>
{
    api.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            return Task.CompletedTask;
        });
        await next();
    });
    api.UseExceptionHandler();
    api.UseStatusCodePages();
});

// The screens answer as the Web host does: the error page, and the strict content policy with its nonce.
app.UseWhen(context => !StandaloneHost.IsApi(context.Request.Path), web =>
{
    if (!app.Environment.IsDevelopment())
    {
        web.UseExceptionHandler("/Error");
    }

    web.UseBmpSecurityHeaders();
});

if (app.Configuration.GetValue<bool>("Standalone:Https"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseRouting();
app.UseAuthentication();
app.UseWhen(context => !StandaloneHost.IsApi(context.Request.Path), web => web.UseRequestLocalization(CultureSetup.Options()));
app.UseWhen(context => StandaloneHost.IsApi(context.Request.Path), api => api.UseRateLimiter()); // the limits are for API callers, not for a page and its files
app.UseAuthorization();

app.MapBmpHealth();
app.MapWebhooks();
app.MapApiV1();
if (app.Configuration.GetValue("OpenApi:Enabled", true))
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

StandaloneHost.AnnounceWhenStarted(app, dataDirectory);

try
{
    app.Run();
}
catch (OperationCanceledException)
{
    return 0; // Windows asked the service to stop while it was still starting (upgrade, uninstall, shutdown)
}
catch (Exception ex) when (StandaloneHost.IsStartupFailure(ex))
{
    return 3; // StartupService has said why
}

return 0;

/// <summary>Public so the host tests can start the real thing.</summary>
public partial class Program;
