using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Bmp.Infrastructure.Identity;

/// <summary>The API's token settings. The signing key is a certificate in the Windows store in production (Architecture §8); a plain key is for development and tests.</summary>
public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "bmp";

    public string Audience { get; set; } = "bmp-api";

    /// <summary>Production: the thumbprint of a certificate in LocalMachine\My, with its private key readable by the app identity.</summary>
    public string? CertificateThumbprint { get; set; }

    /// <summary>Development and tests: a secret of at least 32 characters. Not used when a certificate is configured.</summary>
    public string? SigningKey { get; set; }

    public int AccessMinutes { get; set; } = 15;

    public int RefreshDays { get; set; } = 30;
}

/// <summary>One place that knows how the API's tokens are signed and checked, so the issuer and the bearer middleware cannot disagree.</summary>
internal sealed class JwtKeys
{
    public JwtKeys(IOptions<JwtOptions> options, IHostEnvironmentAccessor environment, ILogger<JwtKeys> logger)
    {
        var o = options.Value;
        if (!string.IsNullOrWhiteSpace(o.CertificateThumbprint))
        {
            using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            var certificate = store.Certificates.Find(X509FindType.FindByThumbprint, o.CertificateThumbprint, validOnly: false).OfType<X509Certificate2>().FirstOrDefault()
                ?? throw new InvalidOperationException("The JWT signing certificate was not found in the machine store.");
            Key = new X509SecurityKey(certificate);
            Algorithm = SecurityAlgorithms.RsaSha256;
        }
        else if (!string.IsNullOrWhiteSpace(o.SigningKey))
        {
            if (o.SigningKey.Length < 32)
            {
                throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters.");
            }

            Key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.SigningKey));
            Algorithm = SecurityAlgorithms.HmacSha256;
        }
        else if (environment.IsDevelopment)
        {
            // Development without a configured key: a fresh one for this process. Tokens stop working when it restarts, which is fine for development.
            logger.LogWarning("No JWT signing key is configured; using a temporary one for this process (development only).");
            Key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(48));
            Algorithm = SecurityAlgorithms.HmacSha256;
        }
        else
        {
            throw new InvalidOperationException("Configure Jwt:CertificateThumbprint (production) or Jwt:SigningKey.");
        }
    }

    public SecurityKey Key { get; }

    public string Algorithm { get; }

    public SigningCredentials Credentials => new(Key, Algorithm);

    public TokenValidationParameters Validation(JwtOptions o) => new()
    {
        ValidIssuer = o.Issuer,
        ValidAudience = o.Audience,
        IssuerSigningKey = Key,
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ValidAlgorithms = [Algorithm],
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = ClaimTypes.Name,
        RoleClaimType = ClaimTypes.Role,
    };
}

/// <summary>Tells <see cref="JwtKeys"/> whether it may invent a development key, without depending on a host type.</summary>
internal interface IHostEnvironmentAccessor
{
    bool IsDevelopment { get; }
}

internal sealed class HostEnvironmentAccessor(Microsoft.Extensions.Hosting.IHostEnvironment? environment = null) : IHostEnvironmentAccessor
{
    public bool IsDevelopment => environment is not null && Microsoft.Extensions.Hosting.HostEnvironmentEnvExtensions.IsDevelopment(environment);
}

internal sealed class TokenService(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    IUserClaimsPrincipalFactory<AppUser> principals,
    IUserActivities activities,
    AppDbContext db,
    JwtKeys keys,
    IOptions<JwtOptions> options,
    IClock clock) : ITokenService
{
    public async Task<Result<TokenPair>> SignInAsync(string email, string password, Guid? activityId, CancellationToken cancellationToken = default)
    {
        var user = string.IsNullOrWhiteSpace(email) ? null : await users.FindByEmailAsync(email.Trim());
        var invalid = Error.Forbidden("AUTH-1", "Errors.Auth.InvalidCredentials");
        if (user is null || user.Status != UserStatus.Active)
        {
            return invalid; // the same answer for unknown, disabled and wrong password: nothing to enumerate
        }

        var check = await signIn.CheckPasswordSignInAsync(user, password ?? string.Empty, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return Error.Forbidden("AUTH-2", "Errors.Auth.LockedOut");
        }

        if (!check.Succeeded)
        {
            return invalid;
        }

        return await IssueAsync(user, activityId, cancellationToken);
    }

    public async Task<Result<TokenPair>> RefreshAsync(string refreshToken, Guid? activityId, CancellationToken cancellationToken = default)
    {
        var unusable = Error.Forbidden("AUTH-5", "Errors.Auth.RefreshTokenInvalid");
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return unusable;
        }

        var hash = Hash(refreshToken);
        var now = clock.UtcNow.UtcDateTime;
        var stored = await db.Set<RefreshToken>().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (stored is null)
        {
            return unusable;
        }

        if (stored.RevokedAtUtc is not null)
        {
            // A token that was already used is being shown again: someone holds a copy. Cut every live token of this user (reuse detection).
            var live = await db.Set<RefreshToken>().Where(t => t.UserId == stored.UserId && t.RevokedAtUtc == null).ToListAsync(cancellationToken);
            foreach (var token in live)
            {
                token.Revoke(now);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Error.Forbidden("AUTH-6", "Errors.Auth.RefreshTokenReused");
        }

        if (stored.ExpiresAtUtc <= now)
        {
            return unusable;
        }

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null || user.Status != UserStatus.Active || await users.IsLockedOutAsync(user))
        {
            return unusable;
        }

        // The chain keeps its Activity unless the client asks for another one, which is checked like any switch (ISO-2).
        var issued = await IssueAsync(user, activityId ?? stored.ActivityId, cancellationToken, replacing: stored);
        return issued;
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var hash = Hash(refreshToken);
        var stored = await db.Set<RefreshToken>().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (stored is not null && stored.RevokedAtUtc is null)
        {
            stored.Revoke(clock.UtcNow.UtcDateTime);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<Result<TokenPair>> IssueAsync(AppUser user, Guid? activityId, CancellationToken cancellationToken, RefreshToken? replacing = null)
    {
        var o = options.Value;
        var principal = await principals.CreateAsync(user);
        var identity = (ClaimsIdentity)principal.Identity!;

        if (activityId is { } wanted)
        {
            var enterable = (await activities.ListAsync(user.Id, cancellationToken)).Any(a => a.ActivityId == wanted && a.CanEnter);
            if (!enterable)
            {
                // An Activity the user does not belong to is indistinguishable from one that does not exist (ISO-3).
                return Error.NotFound("AUTH-4", "Errors.Activities.NotFound");
            }

            foreach (var claim in identity.FindAll(Bmp.Application.Abstractions.BmpClaims.ActivityId).ToList())
            {
                identity.RemoveClaim(claim);
            }

            identity.AddClaim(new Claim(Bmp.Application.Abstractions.BmpClaims.ActivityId, wanted.ToString()));
        }

        var chosen = Guid.TryParse(identity.FindFirst(Bmp.Application.Abstractions.BmpClaims.ActivityId)?.Value, out var current) ? current : (Guid?)null;
        var now = clock.UtcNow.UtcDateTime;
        var accessExpires = now.AddMinutes(o.AccessMinutes);
        var handler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        var access = handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = identity,
            Issuer = o.Issuer,
            Audience = o.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = accessExpires,
            SigningCredentials = keys.Credentials,
        });

        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var refreshExpires = now.AddDays(o.RefreshDays);
        var hash = Hash(refresh);
        db.Set<RefreshToken>().Add(RefreshToken.Issue(user.Id, hash, chosen, refreshExpires));
        replacing?.Revoke(now, hash);
        await db.SaveChangesAsync(cancellationToken);

        return new TokenPair(access, accessExpires, refresh, refreshExpires, chosen);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public static class JwtRegistration
{
    /// <summary>The token issuer for the Api host. The bearer middleware is added by the host with <see cref="JwtOptions"/>.</summary>
    public static IServiceCollection AddBmpTokens(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddSingleton<IHostEnvironmentAccessor, HostEnvironmentAccessor>();
        services.AddSingleton<JwtKeys>();
        services.AddScoped<ITokenService, TokenService>();
        return services;
    }

    /// <summary>The settings for <c>AddJwtBearer</c>: the same keys the issuer signs with.</summary>
    public static TokenValidationParameters TokenValidation(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<JwtKeys>().Validation(services.GetRequiredService<IOptions<JwtOptions>>().Value);
    }
}

public static class BearerRegistration
{
    /// <summary>Bearer-token authentication for the Api host (Architecture §8): the same keys the issuer signs with, the claims left as they are, and the Platform Admin policy.</summary>
    public static IServiceCollection AddBmpBearerAuthentication(this IServiceCollection services, bool requireHttps)
    {
        services.AddAuthentication(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)
            .Configure<IServiceProvider>((options, sp) =>
            {
                options.MapInboundClaims = false; // the claims are the ones the platform reads (ClaimTypes.NameIdentifier, bmp:activity, ...)
                options.RequireHttpsMetadata = requireHttps;
                options.TokenValidationParameters = JwtRegistration.TokenValidation(sp);
            });
        services.AddAuthorization(options =>
            options.AddPolicy(Bmp.Application.Authorization.PolicyNames.PlatformAdmin, policy => policy.RequireRole(IdentityRoles.PlatformAdmin)));
        return services;
    }
}
