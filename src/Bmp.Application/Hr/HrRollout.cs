using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Modules;
using Bmp.Application.Subscriptions;
using Bmp.Domain.Hr;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

/// <summary>HR-11: the leave types a new Activity starts with, following the Omani Labour Law. The owner edits them freely afterwards.</summary>
internal static class HrDefaults
{
    public static IEnumerable<LeaveType> LeaveTypes()
    {
        (string Code, string Name, string NameAr, LeaveKind Kind, decimal Days, bool Paid, bool Calendar, decimal Carry)[] rows =
        [
            ("ANNUAL", "Annual leave", "إجازة سنوية", LeaveKind.Annual, 30m, true, false, 15m),
            ("SICK", "Sick leave", "إجازة مرضية", LeaveKind.Sick, 70m, true, true, 0m),
            ("UNPAID", "Unpaid leave", "إجازة بدون راتب", LeaveKind.Unpaid, 0m, false, false, 0m),
            ("MATERNITY", "Maternity leave", "إجازة وضع", LeaveKind.Maternity, 98m, true, true, 0m),
            ("PATERNITY", "Paternity leave", "إجازة أبوة", LeaveKind.Paternity, 7m, true, false, 0m),
            ("MARRIAGE", "Marriage leave", "إجازة زواج", LeaveKind.Marriage, 3m, true, false, 0m),
            ("BEREAVEMENT", "Bereavement leave", "إجازة وفاة", LeaveKind.Bereavement, 3m, true, false, 0m),
            ("HAJJ", "Hajj leave", "إجازة حج", LeaveKind.Hajj, 15m, true, false, 0m),
        ];
        foreach (var row in rows)
        {
            yield return LeaveType.Create(row.Code, row.Name, row.NameAr, row.Kind, row.Days, row.Paid, row.Calendar, row.Carry).Value;
        }
    }

    /// <summary>Adds the settings row and the leave types an Activity has not got yet.</summary>
    public static async Task EnsureAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Set<HrSettings>().AnyAsync(cancellationToken))
        {
            db.Set<HrSettings>().Add(HrSettings.Oman());
        }

        if (!await db.Set<LeaveType>().AnyAsync(cancellationToken))
        {
            db.Set<LeaveType>().AddRange(LeaveTypes());
        }
    }
}

/// <summary>ACT-2: a new Activity starts with the HR settings and leave types.</summary>
internal sealed class DefaultHrSeeder(IAppDbContext db) : IActivitySeeder
{
    public Task SeedAsync(Activity activity, CancellationToken cancellationToken) => HrDefaults.EnsureAsync(db, cancellationToken);
}

/// <summary>
/// For Activities that existed before the HR module: turns the module on where the plan has it, gives the system roles the HR permissions
/// their template grants (once: a permission an owner removed later stays removed), and adds the HR settings and leave types.
/// Safe to run at every start; it runs outside any tenant (AR-22) and treats each Activity by itself.
/// </summary>
public sealed class HrRollout(IAppDbContext db, ITenantContext tenant, ITenantScope scope)
{
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The HR rollout runs outside any tenant context.");
        }

        var ids = await db.Set<Activity>().AsNoTracking().Select(a => a.Id).ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var id in ids)
        {
            try
            {
                using (scope.BeginPlatform(id))
                {
                    if (await RollOutAsync(cancellationToken))
                    {
                        changed++;
                    }
                }
            }
            catch (ActivityReadOnlyException)
            {
                // An archived or rejected Activity is left as it is.
            }
            finally
            {
                db.DiscardChanges();
            }
        }

        return changed;
    }

    private async Task<bool> RollOutAsync(CancellationToken cancellationToken)
    {
        var changed = false;
        var latest = await db.Set<Subscription>().AsNoTracking().OrderByDescending(s => s.CreatedAtUtc)
            .Select(s => new { s.PlanId, s.Status }).FirstOrDefaultAsync(cancellationToken);
        if (latest is { Status: SubscriptionStatus.Trial or SubscriptionStatus.Active or SubscriptionStatus.GracePeriod })
        {
            await PlanModuleSync.ApplyAsync(db, latest.PlanId, cancellationToken);
        }

        var hrCodes = Permissions.All.Where(p => p.ModuleCode == ModuleCodes.Hr).Select(p => p.Code).ToList();
        var alreadyGranted = await db.Set<RolePermission>().AnyAsync(p => hrCodes.Contains(p.PermissionCode), cancellationToken);
        if (!alreadyGranted)
        {
            var roles = await db.Set<Role>().Include(r => r.Permissions).Where(r => r.SystemRoleKey != null).ToListAsync(cancellationToken);
            foreach (var role in roles)
            {
                var template = SystemRoles.All.SingleOrDefault(t => t.Key == role.SystemRoleKey);
                if (template is null)
                {
                    continue;
                }

                foreach (var code in template.Permissions.Where(hrCodes.Contains))
                {
                    changed |= role.Grant(code);
                }
            }

            if (changed)
            {
                await ModuleChange.BumpMembersAsync(db, cancellationToken);
            }
        }

        if (!await db.Set<HrSettings>().AnyAsync(cancellationToken))
        {
            await HrDefaults.EnsureAsync(db, cancellationToken);
            changed = true;
        }

        await db.SaveChangesAsync(cancellationToken);

        return changed;
    }
}
