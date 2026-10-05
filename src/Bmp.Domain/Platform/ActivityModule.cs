using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

/// <summary>PLN-2.</summary>
public enum ModuleSource
{
    Plan,
    AdminOverride,
    System,
}

/// <summary>
/// The effective module set of an Activity (ERD §3.7, PLN-2). A permission is effective only when its module
/// is enabled here (ROL-2). Enable/disable with dependency rules arrives in Phase 2.2.
/// </summary>
public sealed class ActivityModule : TenantEntity, IAudited
{
    private ActivityModule()
    {
        ModuleCode = string.Empty;
    }

    public string ModuleCode { get; private set; }

    public bool IsEnabled { get; private set; }

    public ModuleSource Source { get; private set; }

    /// <summary>Required for admin overrides (PLN-3).</summary>
    public string? Reason { get; private set; }

    public static ActivityModule Enabled(string moduleCode, ModuleSource source, string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleCode);
        if (source == ModuleSource.AdminOverride && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("An admin override needs a reason (PLN-3).");
        }

        return new ActivityModule { ModuleCode = moduleCode, IsEnabled = true, Source = source, Reason = reason };
    }

    /// <summary>PLN-2, PLN-3. Returns false when nothing changed (already enabled).</summary>
    public bool Enable(ModuleSource source, string? reason)
    {
        RequireReason(source, reason);
        if (IsEnabled)
        {
            return false;
        }

        IsEnabled = true;
        Source = source;
        Reason = reason?.Trim();
        return true;
    }

    /// <summary>PLN-3: turning off a module outside the plan is an admin override and needs a reason.</summary>
    public bool Disable(ModuleSource source, string? reason)
    {
        RequireReason(source, reason);
        if (!IsEnabled)
        {
            return false;
        }

        IsEnabled = false;
        Source = source;
        Reason = reason?.Trim();
        return true;
    }

    private static void RequireReason(ModuleSource source, string? reason)
    {
        if (source == ModuleSource.AdminOverride && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("An admin override needs a reason (PLN-3).");
        }
    }
}
