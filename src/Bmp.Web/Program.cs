using Bmp.Application;
using Bmp.Application.Authorization;
using Bmp.Infrastructure;
using Bmp.Infrastructure.Health;
using Bmp.Infrastructure.Logging;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Persistence;
using Bmp.Web;
using Bmp.Web.Localization;
using Bmp.Web.Security;

var builder = WebApplication.CreateBuilder(args);
builder.AddBmpLogging("web");
builder.Services.AddBmpHealthChecks();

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
builder.Services.AddApplication().AddInfrastructure(builder.Configuration).AddBmpAuthentication(builder.Configuration);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseBmpSecurityHeaders();
app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthentication();
app.UseRequestLocalization(CultureSetup.Options());
app.UseAuthorization();

app.MapBmpHealth();
app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

if (app.Environment.IsDevelopment())
{
    await app.Services.MigrateAsync();

    // Businesses that existed before the HR module get it (plan, permissions, default leave types).
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<Bmp.Application.Hr.HrRollout>().RunAsync();
}

await app.Services.SeedPlatformAdminAsync(app.Configuration);

app.Run();