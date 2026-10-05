using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Querying;
using Bmp.Application.Users;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Users;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListMembersQuery, Result<PagedResult<MemberView>>> listMembers,
    IHandler<ListInvitationsQuery, Result<IReadOnlyList<InvitationView>>> listInvitations,
    IHandler<Bmp.Application.Roles.ListRolesQuery, Result<IReadOnlyList<Bmp.Application.Roles.RoleView>>> listRoles,
    IHandler<InviteMemberCommand, Result<InvitationLink>> invite,
    IHandler<RevokeInvitationCommand, Result> revoke,
    IHandler<ChangeMemberRolesCommand, Result> changeRoles,
    IHandler<SetMemberBranchScopeCommand, Result> setScope,
    IHandler<AssignMemberBranchesCommand, Result> assignBranches,
    IHandler<Bmp.Application.Branches.ListBranchesQuery, Result<IReadOnlyList<Bmp.Application.Branches.BranchView>>> listBranches,
    IHandler<DeactivateMemberCommand, Result> deactivate,
    IHandler<ReactivateMemberCommand, Result> reactivate) : PageModel
{
    public IReadOnlyList<MemberView> Members { get; private set; } = [];

    public IReadOnlyList<InvitationView> Invitations { get; private set; } = [];

    public IReadOnlyList<Bmp.Application.Roles.RoleView> Roles { get; private set; } = [];

    public IReadOnlyList<Bmp.Application.Branches.BranchView> Branches { get; private set; } = [];

    public bool CanManage { get; private set; }

    public InvitationLink? InviteLink { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostInviteAsync(string? email, Guid[]? roleIds, BranchScope scope)
    {
        var result = await invite.HandleAsync(new InviteMemberCommand(email ?? string.Empty, roleIds ?? [], scope), HttpContext.RequestAborted);
        if (result.IsSuccess)
        {
            InviteLink = result.Value;
        }

        return await Done(result, "Invitation created.");
    }

    public Task<IActionResult> OnPostRevokeAsync(Guid id) => Run(ct => revoke.HandleAsync(new RevokeInvitationCommand(id), ct), "Invitation revoked.");

    public Task<IActionResult> OnPostRolesAsync(Guid membershipId, Guid[]? roleIds) =>
        Run(ct => changeRoles.HandleAsync(new ChangeMemberRolesCommand(membershipId, roleIds ?? []), ct), "Roles saved.");

    public Task<IActionResult> OnPostBranchesAsync(Guid membershipId, Guid[]? branchIds) =>
        Run(ct => assignBranches.HandleAsync(new AssignMemberBranchesCommand(membershipId, branchIds ?? []), ct), "Assigned branches saved.");

    public Task<IActionResult> OnPostScopeAsync(Guid membershipId, BranchScope scope) =>
        Run(ct => setScope.HandleAsync(new SetMemberBranchScopeCommand(membershipId, scope), ct), "Branch scope saved.");

    public Task<IActionResult> OnPostDeactivateAsync(Guid membershipId) =>
        Run(ct => deactivate.HandleAsync(new DeactivateMemberCommand(membershipId), ct), "Member deactivated. Access ends on their next request.");

    public Task<IActionResult> OnPostReactivateAsync(Guid membershipId) =>
        Run(ct => reactivate.HandleAsync(new ReactivateMemberCommand(membershipId), ct), "Member reactivated.");

    private async Task<IActionResult> Run(Func<CancellationToken, Task<Result>> action, string success) =>
        await Done(await action(HttpContext.RequestAborted), success);

    private async Task<IActionResult> Done(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        var access = await permissions.GetAccessAsync(HttpContext.RequestAborted);
        CanManage = access?.Has(Permissions.Users.Manage) == true;

        var members = await listMembers.HandleAsync(new ListMembersQuery(PageSize: PageRequest.MaxPageSize), HttpContext.RequestAborted);
        Members = members.IsSuccess ? members.Value.Items : [];
        var invitations = await listInvitations.HandleAsync(new ListInvitationsQuery(), HttpContext.RequestAborted);
        Invitations = invitations.IsSuccess ? invitations.Value : [];

        if (access?.Has(Permissions.Branches.View) == true)
        {
            var branches = await listBranches.HandleAsync(new Bmp.Application.Branches.ListBranchesQuery(), HttpContext.RequestAborted);
            Branches = branches.IsSuccess ? branches.Value.Where(b => b.Status == Bmp.Domain.Core.RecordStatus.Active).ToList() : [];
        }

        if (access?.Has(Permissions.Roles.View) == true)
        {
            var roles = await listRoles.HandleAsync(new Bmp.Application.Roles.ListRolesQuery(), HttpContext.RequestAborted);
            Roles = roles.IsSuccess ? roles.Value.Where(r => r.Status == RoleStatus.Active).ToList() : [];
        }
    }
}