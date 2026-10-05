using System.Security.Claims;
using Bmp.Application;
using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure;
using Bmp.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>USR-1, USR-4, AR-20: accounts, the claims issued at sign-in, and Activity switching.</summary>
public sealed class AccountTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private const string GoodPassword = "Str0ngPassword";

    [Fact]
    public async Task Registering_creates_an_unconfirmed_user_unless_auto_confirm_is_on()
    {
        await using var production = Provider(autoConfirm: false);
        await using var development = Provider(autoConfirm: true);

        var a = await Register(production, $"{Guid.NewGuid():N}@test.local");
        var b = await Register(development, $"{Guid.NewGuid():N}@test.local");

        a.IsSuccess.ShouldBeTrue();
        (await Find(production, a.Value)).EmailConfirmed.ShouldBeFalse();
        (await Find(development, b.Value)).EmailConfirmed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_duplicate_email_is_a_conflict_whatever_its_case()
    {
        await using var provider = Provider();
        var email = $"{Guid.NewGuid():N}@test.local";
        (await Register(provider, email)).IsSuccess.ShouldBeTrue();

        var again = await Register(provider, email.ToUpperInvariant());

        again.Error!.Type.ShouldBe(ErrorType.Conflict);
        again.Error.Code.ShouldBe("AUTH-3");
    }

    [Theory]
    [InlineData("short1A")]
    [InlineData("alllowercase123")]
    [InlineData("NoDigitsHereAtAll")]
    public async Task A_weak_password_is_a_validation_error(string password)
    {
        await using var provider = Provider();

        var result = await Register(provider, $"{Guid.NewGuid():N}@test.local", password);

        result.Error!.Type.ShouldBe(ErrorType.Validation);
        result.Error.Details!["Password"].ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Missing_fields_are_validation_errors()
    {
        await using var provider = Provider();
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IAccountService>()
            .RegisterAsync(new RegisterAccountRequest("not-an-email", GoodPassword, " "));

        result.Error!.Details!.Keys.ShouldBe(["Email", "FullName"], ignoreOrder: true);
    }

    [Fact]
    public async Task The_claims_carry_the_only_Activity_the_verified_flag_and_the_culture()
    {
        await using var provider = Provider(autoConfirm: true);
        var userId = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var activity = await ActivityFor(userId, ActivityStatus.Active);

        var principal = await Claims(provider, userId);

        principal.FindFirstValue(BmpClaims.ActivityId).ShouldBe(activity.ToString());
        principal.FindFirstValue(BmpClaims.EmailVerified).ShouldBe("true");
        principal.FindFirstValue(BmpClaims.Culture).ShouldBe("ar-OM");
        principal.FindFirstValue(ClaimTypes.NameIdentifier).ShouldBe(userId.ToString());
    }

    [Fact]
    public async Task Without_a_membership_there_is_no_Activity_claim_and_an_unverified_email_says_so()
    {
        await using var provider = Provider(autoConfirm: false);
        var userId = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;

        var principal = await Claims(provider, userId);

        principal.FindFirst(BmpClaims.ActivityId).ShouldBeNull();
        principal.FindFirstValue(BmpClaims.EmailVerified).ShouldBe("false");
    }

    [Fact]
    public async Task With_several_Activities_the_last_active_one_is_chosen_and_a_cancelled_one_never_is()
    {
        await using var provider = Provider();
        var userId = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var first = await ActivityFor(userId, ActivityStatus.Active);
        var second = await ActivityFor(userId, ActivityStatus.Active);
        var cancelled = await ActivityFor(userId, ActivityStatus.Cancelled);

        (await Claims(provider, userId)).FindFirst(BmpClaims.ActivityId).ShouldBeNull(); // ambiguous: they pick

        await SetActive(provider, userId, second);
        (await Claims(provider, userId)).FindFirstValue(BmpClaims.ActivityId).ShouldBe(second.ToString());

        await SetActive(provider, userId, cancelled);
        (await Claims(provider, userId)).FindFirst(BmpClaims.ActivityId).ShouldBeNull(); // cannot enter, falls back to nothing
        first.ShouldNotBe(second);
    }

    [Fact]
    public async Task A_deactivated_membership_removes_the_Activity_from_the_list_and_the_claim()
    {
        await using var provider = Provider();
        var userId = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var activity = await ActivityFor(userId, ActivityStatus.Active, owner: false);
        (await Claims(provider, userId)).FindFirstValue(BmpClaims.ActivityId).ShouldBe(activity.ToString());

        await using (var db = fixture.Create(activity).Db)
        {
            (await db.Set<ActivityMembership>().SingleAsync(m => m.UserId == userId)).Deactivate(fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            await db.SaveChangesAsync();
        }

        (await Claims(provider, userId)).FindFirst(BmpClaims.ActivityId).ShouldBeNull();
        using var scope = provider.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IUserActivities>().ListAsync(userId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_the_users_own_memberships_are_listed()
    {
        await using var provider = Provider();
        var mine = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var theirs = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var myActivity = await ActivityFor(mine, ActivityStatus.Active);
        await ActivityFor(theirs, ActivityStatus.Active);

        using var scope = provider.CreateScope();
        var list = await scope.ServiceProvider.GetRequiredService<IUserActivities>().ListAsync(mine);

        list.Select(a => a.ActivityId).ShouldBe([myActivity]);
        list.Single().IsOwner.ShouldBeTrue();
    }

    [Fact]
    public async Task Switching_to_an_Activity_the_user_does_not_belong_to_looks_like_it_does_not_exist()
    {
        await using var provider = Provider();
        var userId = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var stranger = (await Register(provider, $"{Guid.NewGuid():N}@test.local")).Value;
        var foreign = await ActivityFor(stranger, ActivityStatus.Active);

        using var scope = provider.CreateScope();
        Sign(scope, userId);
        var result = await scope.ServiceProvider.GetRequiredService<IAccountService>().SwitchActivityAsync(foreign);

        result.Error!.Type.ShouldBe(ErrorType.NotFound);
        (await scope.ServiceProvider.GetRequiredService<IUserActivities>().GetActiveAsync(userId)).ShouldBeNull();
    }

    [Fact]
    public async Task Sign_in_does_not_reveal_whether_the_account_exists()
    {
        await using var provider = Provider();
        var email = $"{Guid.NewGuid():N}@test.local";
        await Register(provider, email);

        using var scope = provider.CreateScope();
        var account = scope.ServiceProvider.GetRequiredService<IAccountService>();
        var wrongPassword = await account.SignInAsync(email, "Wrong-Password-1", false);
        var unknown = await account.SignInAsync($"nobody-{Guid.NewGuid():N}@test.local", GoodPassword, false);

        wrongPassword.Error!.Code.ShouldBe("AUTH-1");
        unknown.Error!.Code.ShouldBe("AUTH-1");
        unknown.Error.Message.ShouldBe(wrongPassword.Error.Message);
    }

    [Fact]
    public async Task The_Platform_Admin_seed_is_idempotent_and_grants_the_role()
    {
        var email = $"admin-{Guid.NewGuid():N}@test.local";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString,
            ["PlatformAdmin:Email"] = email,
            ["PlatformAdmin:Password"] = GoodPassword,
        }).Build();
        await using var provider = Provider(configuration);

        await provider.SeedPlatformAdminAsync(configuration);
        await provider.SeedPlatformAdminAsync(configuration);

        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var admin = (await users.FindByEmailAsync(email))!;
        (await users.IsInRoleAsync(admin, IdentityRoles.PlatformAdmin)).ShouldBeTrue();
        (await Claims(provider, admin.Id)).IsInRole(IdentityRoles.PlatformAdmin).ShouldBeTrue();
    }

    private async Task<Guid> ActivityFor(Guid userId, ActivityStatus status, bool owner = true)
    {
        var id = fixture.NewTenant();
        await using (var db = fixture.Create(id).Db)
        {
            db.Add(owner ? ActivityMembership.PrimaryOwner(userId) : ActivityMembership.Member(userId, BranchScope.All));
            await db.SaveChangesAsync(); // before any status change: a cancelled Activity accepts no writes (ACT-6)
        }

        await using var platform = fixture.Create(null).Db;
        var activity = await platform.Set<Activity>().SingleAsync(a => a.Id == id);
        if (status != ActivityStatus.PendingApproval)
        {
            activity.Approve(fixture.User.UserId, fixture.Clock.UtcNow.UtcDateTime);
        }

        if (status == ActivityStatus.Cancelled)
        {
            activity.Cancel("Closing", fixture.Clock.UtcNow.UtcDateTime);
        }

        await platform.SaveChangesAsync();
        return id;
    }
    private async Task<ClaimsPrincipal> Claims(ServiceProvider provider, Guid userId)
    {
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<AppUser>>();
        return await factory.CreateAsync((await users.FindByIdAsync(userId.ToString()))!);
    }

    private static async Task SetActive(ServiceProvider provider, Guid userId, Guid activityId)
    {
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUserActivities>().SetActiveAsync(userId, activityId);
    }

    private static async Task<AppUser> Find(ServiceProvider provider, Guid id)
    {
        using var scope = provider.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByIdAsync(id.ToString()))!;
    }

    private static async Task<Result<Guid>> Register(ServiceProvider provider, string email, string password = GoodPassword)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAccountService>()
            .RegisterAsync(new RegisterAccountRequest(email, password, "Test User"));
    }

    private static void Sign(IServiceScope scope, Guid userId)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        };
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
    }

    private ServiceProvider Provider(bool autoConfirm = false)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString,
            ["Auth:AutoConfirmEmail"] = autoConfirm ? "true" : "false",
        }).Build();
        return Provider(configuration);
    }

    private static ServiceProvider Provider(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication().AddInfrastructure(configuration).AddBmpAuthentication(configuration);
        return services.BuildServiceProvider();
    }
}
