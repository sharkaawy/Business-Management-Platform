using Bmp.Application.Invitations;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>USR-4: single-use, expiring, email-bound invitations that carry no tenant id in the request.</summary>
public sealed class AcceptInvitationTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenant = NewTenantWithTrial(fixture);

    private static Guid NewTenantWithTrial(DbFixture fixture)
    {
        var id = fixture.NewTenant();
        fixture.AddTrial(id);
        return id;
    }

    [Fact]
    public async Task Accepting_creates_a_membership_with_the_invited_roles()
    {
        var (token, roleId) = await SeedInvitation("new@test.local");
        var (userId, email) = await NewUser("new@test.local");

        var result = await Accept(token, userId, email);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ActivityId.ShouldBe(_tenant);

        await using var db = fixture.Create(_tenant).Db;
        var membership = await db.Set<ActivityMembership>().Include(m => m.Roles).SingleAsync(m => m.UserId == userId);
        membership.IsActive.ShouldBeTrue();
        membership.IsOwner.ShouldBeFalse();
        membership.ActiveRoleIds.ShouldBe([roleId]);
        (await db.Set<Invitation>().SingleAsync(i => i.Email == "NEW@TEST.LOCAL")).Status.ShouldBe(InvitationStatus.Accepted);
    }

    [Fact]
    public async Task An_invitation_is_single_use()
    {
        var (token, _) = await SeedInvitation("once@test.local");
        var (userId, email) = await NewUser("once@test.local");
        (await Accept(token, userId, email)).IsSuccess.ShouldBeTrue();

        var again = await Accept(token, userId, email);

        again.IsFailure.ShouldBeTrue();
        again.Error.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task Another_users_email_is_refused()
    {
        var (token, _) = await SeedInvitation("owner@test.local");
        var (userId, email) = await NewUser("someone-else@test.local");

        var result = await Accept(token, userId, email);

        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Forbidden);
    }

    [Fact]
    public async Task An_expired_invitation_is_refused()
    {
        var (token, _) = await SeedInvitation("late@test.local", fixture.Clock.UtcNow.UtcDateTime.AddDays(-1));
        var (userId, email) = await NewUser("late@test.local");

        var result = await Accept(token, userId, email);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("USR-4");
    }

    [Fact]
    public async Task An_unverified_email_cannot_accept_an_invitation()
    {
        var (token, _) = await SeedInvitation("unverified@test.local");
        var (userId, email) = await NewUser("unverified@test.local");

        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            var user = new FakeUser { UserId = userId, Email = email, IsEmailVerified = false };
            var result = await new AcceptInvitationHandler(db, tenant, user, fixture.Clock, fixture.GuardFor(db), audit).HandleAsync(new AcceptInvitationCommand(token));

            result.Error!.Type.ShouldBe(ErrorType.Forbidden);
            result.Error.Message.ShouldBe("Errors.Invitations.EmailNotVerified");
        }
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("")]
    public async Task A_malformed_token_looks_like_an_unknown_one(string token)
    {
        var (userId, email) = await NewUser($"{Guid.NewGuid():N}@test.local");

        var result = await Accept(token, userId, email);

        result.Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task A_forged_token_for_another_Activity_finds_nothing()
    {
        var (token, _) = await SeedInvitation("real@test.local");
        var other = fixture.NewTenant();
        var forged = $"{other:N}{token[32..]}";
        var (userId, email) = await NewUser("real@test.local");

        var result = await Accept(forged, userId, email);

        result.Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    private async Task<Result<AcceptedInvitation>> Accept(string token, Guid userId, string email)
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            var user = new FakeUser { UserId = userId, Email = email };
            return await new AcceptInvitationHandler(db, tenant, user, fixture.Clock, fixture.GuardFor(db), audit)
                .HandleAsync(new AcceptInvitationCommand(token));
        }
    }

    private async Task<(string Token, Guid RoleId)> SeedInvitation(string email, DateTime? expiresAtUtc = null)
    {
        await using var db = fixture.Create(_tenant).Db;
        var role = Role.CreateCustom($"R-{Guid.NewGuid().ToString("N")[..12]}", "Invited", null, null);
        db.Add(role);

        var (token, hash) = InvitationTokens.Generate(_tenant);
        db.Add(Invitation.Create(
            email, hash, expiresAtUtc ?? fixture.Clock.UtcNow.UtcDateTime.AddDays(7), BranchScope.All, [role.Id]));
        await db.SaveChangesAsync();
        return (token, role.Id);
    }

    private async Task<(Guid Id, string Email)> NewUser(string email)
    {
        await using var db = fixture.Create(null).Db;
        var user = new AppUser { Id = Guid.NewGuid(), FullName = "Invitee", UserName = $"{Guid.NewGuid():N}", Email = email };
        user.NormalizedUserName = user.UserName.ToUpperInvariant();
        user.NormalizedEmail = email.ToUpperInvariant();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (user.Id, email);
    }
}
