using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Modules;

/// <summary>
/// PLN-3: a Platform Admin enables a module outside the plan. <paramref name="IncludeDependencies"/> is the admin's
/// answer to M-1: true enables the missing dependencies in the same operation, false fails listing them.
/// </summary>
public sealed record EnableModuleCommand(Guid Id, string ModuleCode, string? Reason, bool IncludeDependencies) : ICommand<Result>;

/// <summary>PLN-3, PLN-4, PLN-5.</summary>
public sealed record DisableModuleCommand(Guid Id, string ModuleCode, string? Reason) : ICommand<Result>;

internal static class ModuleChange
{
    public static Error Blocked(string code, string message, IEnumerable<string> modules) =>
        new(code, message, ErrorType.BusinessRule, new Dictionary<string, string[]> { ["Modules"] = [.. modules] });

    /// <summary>Common checks. Returns the Activity or the error that stops the change.</summary>
    public static async Task<(Activity? Activity, Error? Error)> LoadAsync(
        IAppDbContext db, ITenantContext tenant, Guid id, string moduleCode, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.HasTenant)
        {
            return (null, Error.BusinessRule("PLN-3", "Errors.Modules.PlatformAdminOutsideActivity"));
        }

        if (!ModuleGraph.Exists(moduleCode))
        {
            return (null, Error.Validation("PLN-4", "Errors.Modules.Unknown"));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return (null, Error.Validation("PLN-3", "Errors.Modules.ReasonRequired"));
        }

        var activity = await db.Set<Activity>().SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (activity is null)
        {
            return (null, Error.NotFound("PLN-3", "Errors.Activities.NotFound"));
        }

        return activity.Status is ActivityStatus.Active or ActivityStatus.Suspended
            ? (activity, null)
            : (null, Error.BusinessRule("PLN-3", "Errors.Modules.ActivityNotActive"));
    }

    /// <summary>ROL-7: a changed module set changes everyone's effective permissions, so every active member's cache key moves.</summary>
    public static async Task BumpMembersAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        var members = await db.Set<ActivityMembership>().Where(m => m.Status == MembershipStatus.Active).ToListAsync(cancellationToken);
        foreach (var member in members)
        {
            member.BumpPermissionVersion();
        }
    }
}

[PlatformAdminOnly]
public sealed class EnableModuleHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<EnableModuleCommand, Result>
{
    public async Task<Result> HandleAsync(EnableModuleCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var (activity, error) = await ModuleChange.LoadAsync(db, tenant, command.Id, command.ModuleCode, command.Reason, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var rows = await db.Set<ActivityModule>().ToListAsync(cancellationToken);
        var enabled = rows.Where(r => r.IsEnabled).Select(r => r.ModuleCode).ToHashSet();
        if (enabled.Contains(command.ModuleCode))
        {
            return Result.Success();
        }

        var missing = ModuleGraph.MissingFor(command.ModuleCode, enabled);
        if (missing.Count > 0 && !command.IncludeDependencies)
        {
            return ModuleChange.Blocked("PLN-4", "Errors.Modules.MissingDependencies", missing);
        }

        string[] toEnable = [.. missing, command.ModuleCode];
        foreach (var code in toEnable)
        {
            var row = rows.SingleOrDefault(r => r.ModuleCode == code);
            if (row is null)
            {
                db.Set<ActivityModule>().Add(ActivityModule.Enabled(code, ModuleSource.AdminOverride, command.Reason));
            }
            else
            {
                row.Enable(ModuleSource.AdminOverride, command.Reason);
            }
        }

        await ModuleChange.BumpMembersAsync(db, cancellationToken);
        audit.Record("Activity.ModulesEnabled", nameof(Activity), activity.Id.ToString(), newValues: new { Modules = toEnable }, reason: command.Reason);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[PlatformAdminOnly]
public sealed class DisableModuleHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<DisableModuleCommand, Result>
{
    public async Task<Result> HandleAsync(DisableModuleCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var (activity, error) = await ModuleChange.LoadAsync(db, tenant, command.Id, command.ModuleCode, command.Reason, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (ModuleGraph.IsCore(command.ModuleCode))
        {
            return Error.BusinessRule("PLN-5", "Errors.Modules.CoreCannotBeDisabled");
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var rows = await db.Set<ActivityModule>().ToListAsync(cancellationToken);
        var enabled = rows.Where(r => r.IsEnabled).Select(r => r.ModuleCode).ToHashSet();
        if (!enabled.Contains(command.ModuleCode))
        {
            return Result.Success();
        }

        var dependants = ModuleGraph.EnabledDependantsOf(command.ModuleCode, enabled);
        if (dependants.Count > 0)
        {
            return ModuleChange.Blocked("PLN-4", "Errors.Modules.HasEnabledDependants", dependants);
        }

        rows.Single(r => r.ModuleCode == command.ModuleCode).Disable(ModuleSource.AdminOverride, command.Reason);
        await ModuleChange.BumpMembersAsync(db, cancellationToken);
        audit.Record("Activity.ModuleDisabled", nameof(Activity), activity.Id.ToString(), newValues: new { Module = command.ModuleCode }, reason: command.Reason);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
