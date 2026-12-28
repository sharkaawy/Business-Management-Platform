using Bmp.Application.Inventory;
using Bmp.Infrastructure.Inventory;
using Bmp.Application.Catalog;
using Bmp.Infrastructure.Storage;
using Bmp.Application.Abstractions;
using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Numbering;
using Bmp.Infrastructure.Payments;
using Bmp.Infrastructure.Reports;
using Bmp.Application.Finance;
using Bmp.Application.Reports;
using Microsoft.AspNetCore.DataProtection;
using Bmp.Infrastructure.Persistence;
using Bmp.Infrastructure.Tenancy;
using Bmp.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "DefaultConnection";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // AR-29: production supplies ConnectionStrings__DefaultConnection as an environment variable.
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddSingleton<IClock, SystemClock>();
        services.AddHttpContextAccessor();

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantScope>(sp => sp.GetRequiredService<TenantContext>());

        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IRequestContext, RequestContext>();
        services.AddScoped<IDocumentNumbers, DocumentNumberService>();
        services.AddScoped<IStockPostingService, StockPostingService>();
        services.AddScoped<IStockReconciliation, StockReconciliationService>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddSingleton<IAttachmentStore>(new FileAttachmentStore(configuration["Storage:AttachmentsRoot"]));

        services.AddMemoryCache();
        services.AddSingleton<IBackupService>(sp => new Backup.DatabaseBackupService(
            connectionString,
            configuration["Backup:Directory"] is { Length: > 0 } backups ? backups : Path.Combine(AppContext.BaseDirectory, "App_Data", "backups"),
            configuration["Storage:AttachmentsRoot"] is { Length: > 0 } files ? files : Path.Combine(AppContext.BaseDirectory, "App_Data", "attachments"),
            int.TryParse(configuration["Backup:KeepDaily"], out var keep) && keep > 0 ? keep : 14,
            sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Backup.DatabaseBackupService>>()));
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddScoped<IAuthorizationHandler, ModuleHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ModuleDisabledResultHandler>();

        services.AddScoped<AuditBuffer>();
        services.AddScoped<IAuditWriter>(sp => sp.GetRequiredService<AuditBuffer>());

        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString, ConfigureSqlServer));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<ITransactionRunner, TransactionRunner>();

        // OPY-1, AR-30: gateway secrets are encrypted with Data Protection; the key ring is in the database so every host shares it.
        var protection = services.AddDataProtection().SetApplicationName("BMP").PersistKeysToDbContext<AppDbContext>();
        if (configuration["DataProtection:CertificateThumbprint"] is { Length: > 0 } thumbprint)
        {
            using var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine);
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
            var certificate = store.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint, thumbprint, validOnly: false).OfType<System.Security.Cryptography.X509Certificates.X509Certificate2>().FirstOrDefault()
                ?? throw new InvalidOperationException("The Data Protection certificate was not found in the machine store.");
            protection.ProtectKeysWithCertificate(certificate);
        }

        services.AddScoped<ISecretProtector, DataProtectionSecretProtector>();
        services.AddHttpClient(ThawaniProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<IPaymentProvider, ThawaniProvider>();
        services.AddScoped<IPaymentProviderFactory, PaymentProviderFactory>();
        services.AddScoped<IOnlineTransactionLookup, OnlineTransactionLookup>();
        services.AddSingleton<IReportExporter, ClosedXmlReportExporter>();

        return services;
    }

    /// <summary>AR-27: transient errors and deadlocks replay the whole unit of work.</summary>
    internal static void ConfigureSqlServer(SqlServerDbContextOptionsBuilder sql)
    {
        sql.EnableRetryOnFailure();
        // Several included collections load in separate small queries, not one cartesian join (Product: units and prices; documents: lines).
        sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
        sql.MigrationsHistoryTable("__EFMigrationsHistory", Schemas.Ops);
    }
}
