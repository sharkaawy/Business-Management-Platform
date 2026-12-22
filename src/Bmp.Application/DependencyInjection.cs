using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Hr;
using Bmp.Application.Inventory;
using Bmp.Application.Limits;
using Bmp.Application.Pipeline;
using Bmp.Application.Sales;
using Bmp.Application.Subscriptions;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ILimitGuard, LimitGuard>();
        services.AddScoped<ILimitCounter, MemberLimitCounter>();
        services.AddScoped<ILimitCounter, BranchLimitCounter>();
        services.AddScoped<ILimitCounter, WarehouseLimitCounter>();
        services.AddScoped<ILimitCounter, ProductLimitCounter>();
        services.AddScoped<ILimitCounter, AttachmentStorageCounter>();
        services.AddScoped<ILimitCounter, InvoiceMonthLimitCounter>();
        services.AddScoped<IActivitySeeder, DefaultBranchSeeder>();
        services.AddScoped<IActivitySeeder, DefaultUnitSeeder>();
        services.AddScoped<IActivitySeeder, DefaultTaxSeeder>();
        services.AddScoped<IActivitySeeder, DefaultSettingsSeeder>();
        services.AddScoped<IActivitySeeder, DefaultHrSeeder>();
        services.AddScoped<HrRollout>();
        services.AddScoped<ITaxRateResolver, TaxRateResolver>();
        services.AddScoped<IBranchAccess, BranchAccess>();
        services.AddScoped<SubscriptionJob>();
        services.AddScoped<StockReconciliationJob>();
        services.AddScoped<OnlinePaymentApplier>();
        services.AddScoped<OnlinePaymentSync>();
        services.AddScoped<PaymentWebhookProcessor>();
        services.AddScoped<OnlinePaymentExpiryJob>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IdempotencyCleanupJob>();
        services.AddScoped<RefreshTokenCleanupJob>();
        services.AddHandlers(typeof(DependencyInjection).Assembly);
        return services;
    }
}