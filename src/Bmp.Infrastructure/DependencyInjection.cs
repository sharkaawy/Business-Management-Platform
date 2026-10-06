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

        return services;
    }

    /// <summary>AR-27: transient errors and deadlocks replay the whole unit of work.</summary>
    internal static void ConfigureSqlServer(SqlServerDbContextOptionsBuilder sql)
    {
        sql.EnableRetryOnFailure();
        sql.MigrationsHistoryTable("__EFMigrationsHistory", Schemas.Ops);
    }
}
