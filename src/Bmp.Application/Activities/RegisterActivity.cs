using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Activities;

/// <summary>ACT-1: any registered user creates an Activity and becomes its Primary Owner.</summary>
public sealed record RegisterActivityCommand(
    string Name,
    string? NameAr,
    string RegistrationNumber,
    string? TaxNumber,
    string CountryCode) : ICommand<Result<Guid>>;

/// <summary>
/// ACT-2: what an Activity needs on day one beyond its profile, owner and roles (main Branch, default Warehouse,
/// units, taxes, payment methods). Each module registers its own seeder, so Registration stays closed to change.
/// Seeders run inside the registration transaction with the new Activity's tenant scope already open.
/// </summary>
public interface IActivitySeeder
{
    Task SeedAsync(Activity activity, CancellationToken cancellationToken);
}

[AuthenticatedUser]
public sealed class RegisterActivityHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ITenantScope scope,
    ICurrentUser user,
    IClock clock,
    IAuditWriter audit,
    IEnumerable<IActivitySeeder> seeders)
    : IHandler<RegisterActivityCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(RegisterActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.HasTenant)
        {
            return Error.BusinessRule("ACT-1", "Errors.Activities.RegisterOutsideActivity");
        }

        var invalid = Validate(command);
        if (invalid is not null)
        {
            return invalid;
        }

        var country = await db.Set<Country>().SingleOrDefaultAsync(c => c.Code == command.CountryCode, cancellationToken);
        if (country is null)
        {
            return Error.Validation("ACT-1", "Errors.Activities.UnknownCountry");
        }

        var registrationNumber = command.RegistrationNumber.Trim();
        if (await db.Set<Activity>().AnyAsync(a => a.RegistrationNumber == registrationNumber, cancellationToken))
        {
            return Error.Conflict("ACT-11", "Errors.Activities.RegistrationNumberTaken");
        }

        var activity = Activity.Register(
            command.Name, command.NameAr, registrationNumber, command.TaxNumber,
            country.Code, country.DefaultCurrencyCode, country.DefaultTimeZone, defaultCulture: "ar-OM");
        db.Set<Activity>().Add(activity);

        using var _ = scope.BeginPlatform(activity.Id);

        var roles = CreateSystemRoles();
        foreach (var role in roles.Values)
        {
            db.Set<Role>().Add(role);
        }

        var owner = ActivityMembership.PrimaryOwner(user.UserId);
        db.Set<ActivityMembership>().Add(owner);
        owner.AssignRole(roles[SystemRoles.Owner].Id, clock.UtcNow.UtcDateTime, user.UserId);

        foreach (var seeder in seeders)
        {
            await seeder.SeedAsync(activity, cancellationToken);
        }

        audit.Record("Activity.Registered", nameof(Activity), activity.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return activity.Id;
    }

    private static Error? Validate(RegisterActivityCommand command)
    {
        var details = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            details[nameof(command.Name)] = ["Errors.Required"];
        }

        if (string.IsNullOrWhiteSpace(command.RegistrationNumber))
        {
            details[nameof(command.RegistrationNumber)] = ["Errors.Required"];
        }

        if (string.IsNullOrWhiteSpace(command.CountryCode))
        {
            details[nameof(command.CountryCode)] = ["Errors.Required"];
        }

        return details.Count == 0 ? null : Error.Validation("ACT-1", "Errors.Validation", details);
    }

    /// <summary>ACT-2: one editable copy of each system role template, granted its template's permissions.</summary>
    private static Dictionary<string, Role> CreateSystemRoles()
    {
        var roles = new Dictionary<string, Role>();
        foreach (var template in SystemRoles.All)
        {
            var role = Role.CreateSystem(template.Key, template.Key, SystemRoles.ArabicName(template.Key), template.MaxDiscountPercent);
            foreach (var permission in template.Permissions)
            {
                role.Grant(permission);
            }

            roles[template.Key] = role;
        }

        return roles;
    }
}
