using Bmp.Application.Activities;
using Bmp.Application.Branches;
using Bmp.Application.Limits;
using Bmp.Application.Pipeline;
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
        services.AddScoped<IActivitySeeder, DefaultBranchSeeder>();
        services.AddScoped<SubscriptionJob>();
        services.AddHandlers(typeof(DependencyInjection).Assembly);
        return services;
    }
}