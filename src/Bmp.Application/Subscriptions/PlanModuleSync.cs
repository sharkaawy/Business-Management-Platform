using Bmp.Application.Abstractions;
using Bmp.Application.Modules;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Subscriptions;

/// <summary>
/// PLN-2, PLN-11, M-7: the effective module set is the plan's modules plus Platform Admin overrides. Called inside
/// the current Activity's tenant scope when a plan starts, changes or renews. Modules the plan drops are disabled,
/// never deleted (their data is kept, PLN-6); overrides survive a plan change until an admin removes them.
/// </summary>
internal static class PlanModuleSync
{
    public static async Task ApplyAsync(IAppDbContext db, Guid planId, CancellationToken cancellationToken)
    {
        var planModules = (await db.Set<PlanModule>().Where(m => m.PlanId == planId).Select(m => m.ModuleCode).ToListAsync(cancellationToken))
            .ToHashSet();
        var rows = await db.Set<ActivityModule>().ToListAsync(cancellationToken);
        var changed = false;

        foreach (var code in planModules)
        {
            var row = rows.SingleOrDefault(r => r.ModuleCode == code);
            if (row is null)
            {
                db.Set<ActivityModule>().Add(ActivityModule.Enabled(code, ModuleSource.Plan));
                changed = true;
            }
            else if (!row.IsEnabled && row.Source != ModuleSource.AdminOverride)
            {
                changed |= row.Enable(ModuleSource.Plan, null);
            }
        }

        foreach (var row in rows.Where(r => r.IsEnabled && r.Source == ModuleSource.Plan && !planModules.Contains(r.ModuleCode)))
        {
            changed |= row.Disable(ModuleSource.Plan, null);
        }

        if (changed)
        {
            await ModuleChange.BumpMembersAsync(db, cancellationToken);
        }
    }
}
