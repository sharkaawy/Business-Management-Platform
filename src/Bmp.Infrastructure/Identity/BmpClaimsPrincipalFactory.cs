using System.Security.Claims;
using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Bmp.Infrastructure.Identity;

/// <summary>
/// Builds the sign-in principal (AR-20). Besides the Identity defaults (id, name, email, roles) it issues the three
/// claims the platform reads: the active Activity, whether the email is verified, and the culture. The Activity is the
/// user's last active one if they still belong to it, else their only one, else none (they pick on the next page).
/// </summary>
internal sealed class BmpClaimsPrincipalFactory(
    UserManager<AppUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<IdentityOptions> options,
    IUserActivities activities)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole<Guid>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(BmpClaims.Culture, user.PreferredCulture));
        identity.AddClaim(new Claim(BmpClaims.EmailVerified, user.EmailConfirmed ? "true" : "false"));

        var enterable = (await activities.ListAsync(user.Id)).Where(a => a.CanEnter).ToList();
        var chosen = enterable.FirstOrDefault(a => a.ActivityId == user.LastActiveActivityId)
            ?? (enterable.Count == 1 ? enterable[0] : null);
        if (chosen is not null)
        {
            identity.AddClaim(new Claim(BmpClaims.ActivityId, chosen.ActivityId.ToString()));
        }

        return identity;
    }
}