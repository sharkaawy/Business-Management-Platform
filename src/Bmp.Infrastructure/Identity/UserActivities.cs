using Bmp.Application.Abstractions;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Infrastructure.Identity;

/// <summary>
/// The Activities one user belongs to. A user asking "where can I go?" has no tenant yet, so the membership read
/// bypasses the tenant filter (AR-23; this class is on the architecture allowlist). It is scoped to the single
/// <c>userId</c> argument and returns only what the switcher needs.
/// </summary>
internal sealed class UserActivities(AppDbContext db) : IUserActivities
{
    public async Task<IReadOnlyList<UserActivity>> ListAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await (from membership in db.Set<ActivityMembership>().IgnoreQueryFilters()
               where membership.UserId == userId && membership.Status == MembershipStatus.Active
               join activity in db.Set<Activity>() on membership.ActivityId equals activity.Id
               orderby activity.Name
               select new UserActivity(activity.Id, activity.Name, activity.NameAr, activity.Status, membership.IsOwner))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public Task SetActiveAsync(Guid userId, Guid activityId, CancellationToken cancellationToken = default) =>
        db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastActiveActivityId, activityId), cancellationToken);

    public Task<Guid?> GetActiveAsync(Guid userId, CancellationToken cancellationToken = default) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.LastActiveActivityId).FirstOrDefaultAsync(cancellationToken);
}