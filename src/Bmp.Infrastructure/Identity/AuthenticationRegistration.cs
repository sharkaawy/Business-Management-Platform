using Bmp.Application.Abstractions;
using Bmp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bmp.Infrastructure.Identity;

public static class AuthenticationRegistration
{
    /// <summary>ASP.NET Core Identity for every host: users, passwords with lockout, and the claims the platform reads (USR-1, AR-20). No sign-in scheme: the host adds cookies or bearer tokens.</summary>
    public static IServiceCollection AddBmpIdentity(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<AccountOptions>(configuration.GetSection("Auth"));

        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 10;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddClaimsPrincipalFactory<BmpClaimsPrincipalFactory>();

        services.AddScoped<IUserActivities, UserActivities>();
        services.AddScoped<IAccountService, AccountService>();
        return services;
    }

    /// <summary>Cookie authentication on ASP.NET Core Identity for the Web host (USR-1, AR-20).</summary>
    public static IServiceCollection AddBmpAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddBmpIdentity(configuration);
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "bmp.auth";
            options.Cookie.HttpOnly = true;
            // Always, so a TLS-terminating proxy that talks plain HTTP to the app cannot make the cookie travel unprotected; "Auth:SecureCookies": false is for plain-HTTP development only.
            options.Cookie.SecurePolicy = configuration.GetValue("Auth:SecureCookies", true) ? Microsoft.AspNetCore.Http.CookieSecurePolicy.Always : Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/Denied";
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
        });
        services.AddAuthorization(options =>
            options.AddPolicy(Bmp.Application.Authorization.PolicyNames.PlatformAdmin, policy => policy.RequireRole(IdentityRoles.PlatformAdmin)));

        return services;
    }

    /// <summary>
    /// Creates the first Platform Admin from <c>PlatformAdmin:Email</c> and <c>PlatformAdmin:Password</c> when both are
    /// configured (user secrets or environment, never committed). Idempotent: an existing user keeps their password.
    /// </summary>
    public static async Task SeedPlatformAdminAsync(this IServiceProvider services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var email = configuration["PlatformAdmin:Email"];
        var password = configuration["PlatformAdmin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        using var scope = services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("PlatformAdminSeed");

        if (!await roles.RoleExistsAsync(IdentityRoles.PlatformAdmin))
        {
            await roles.CreateAsync(new IdentityRole<Guid>(IdentityRoles.PlatformAdmin) { Id = Guid.NewGuid() });
        }

        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new AppUser { Id = Guid.NewGuid(), UserName = email, Email = email, FullName = "Platform Admin", EmailConfirmed = true };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                log.LogError("Platform admin seed failed: {Errors}", string.Join("; ", created.Errors.Select(e => e.Code)));
                return;
            }
        }

        if (!await users.IsInRoleAsync(user, IdentityRoles.PlatformAdmin))
        {
            await users.AddToRoleAsync(user, IdentityRoles.PlatformAdmin);
        }
    }
}