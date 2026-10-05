using Bmp.Application.Limits;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ILimitGuard, LimitGuard>();
        services.AddScoped<ILimitCounter, MemberLimitCounter>();
        return services;
    }
}