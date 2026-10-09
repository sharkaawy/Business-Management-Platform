using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Users;

/// <summary>
/// BRN-3: limits a member to the listed branches (scope becomes <c>Assigned</c>). BRN-9: with exactly one branch it is
/// also their default. Owners always see every branch and cannot be narrowed.
/// </summary>
public sealed record AssignMemberBranchesCommand(Guid MembershipId, IReadOnlyList<Guid> BranchIds) : ICommand<Result>;

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class AssignMemberBranchesHandler(IAppDbContext db, IPermissionService permissions, IAuditWriter audit)
    : IHandler<AssignMemberBranchesCommand, Result>
{
    public async Task<Result> HandleAsync(AssignMemberBranchesCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var membership = await db.Set<ActivityMembership>().SingleOrDefaultAsync(m => m.Id == request.MembershipId, cancellationToken);
        var caller = await permissions.GetAccessAsync(cancellationToken);
        if (membership is null || caller is null)
        {
            return Error.NotFound("USR-1", "Errors.Users.NotFound");
        }

        if (MemberRules.OwnerOnly(membership, caller) is { } forbidden)
        {
            return forbidden;
        }

        var wanted = request.BranchIds.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return Error.Validation("BRN-3", "Errors.Branches.AtLeastOne");
        }

        var branches = await db.Set<Branch>().Where(b => wanted.Contains(b.Id) && b.Status == RecordStatus.Active).Select(b => b.Id).ToListAsync(cancellationToken);
        if (branches.Count != wanted.Count)
        {
            return Error.NotFound("BRN-3", "Errors.Branches.NotFound");
        }

        var scoped = membership.ChangeBranchScope(BranchScope.Assigned);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        var existing = await db.Set<ActivityMembershipBranch>().Where(a => a.MembershipId == membership.Id).ToListAsync(cancellationToken);
        foreach (var removed in existing.Where(a => !wanted.Contains(a.BranchId)))
        {
            db.Set<ActivityMembershipBranch>().Remove(removed);
        }

        foreach (var added in wanted.Where(id => existing.All(a => a.BranchId != id)))
        {
            db.Set<ActivityMembershipBranch>().Add(ActivityMembershipBranch.Create(membership.Id, added));
        }

        membership.SetDefaultBranch(wanted.Count == 1 ? wanted[0] : null);
        membership.BumpPermissionVersion(); // the cached access carries the branch list, so a changed list must not be served from the old entry
        audit.Record(
            "Member.BranchesAssigned", nameof(ActivityMembership), membership.Id.ToString(),
            new { Branches = existing.Select(a => a.BranchId) }, new { Branches = wanted });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
