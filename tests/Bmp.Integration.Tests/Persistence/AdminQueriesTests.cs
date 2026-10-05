using System.Security.Claims;
using Bmp.Application;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Admin;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>The Platform Admin's read side (2.7c): list, detail and plans, through the real pipeline.</summary>
public sealed class AdminQueriesTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    [Fact]
    public async Task Listing_filters_by_status_and_pages()
    {
        var pending = fixture.NewTenant();
        var approved = fixture.NewTenant();
        await Admin<ApproveActivityCommand, Result>(new ApproveActivityCommand(approved));

        var onlyPending = (await Admin<ListActivitiesQuery, Result<PagedResult<ActivitySummary>>>(new ListActivitiesQuery(ActivityStatus.PendingApproval))).Value;
        var onlyActive = (await Admin<ListActivitiesQuery, Result<PagedResult<ActivitySummary>>>(new ListActivitiesQuery(ActivityStatus.Active))).Value;
        var firstPage = (await Admin<ListActivitiesQuery, Result<PagedResult<ActivitySummary>>>(new ListActivitiesQuery(null, Page: 1, PageSize: 1))).Value;

        onlyPending.Items.Select(a => a.Id).ShouldContain(pending);
        onlyPending.Items.Select(a => a.Id).ShouldNotContain(approved);
        onlyActive.Items.Select(a => a.Id).ShouldContain(approved);
        firstPage.Items.Count.ShouldBe(1);
        firstPage.TotalCount.ShouldBeGreaterThanOrEqualTo(2);
        firstPage.HasNext.ShouldBeTrue();
    }

    [Fact]
    public async Task The_detail_shows_the_trial_its_modules_and_the_member_count_after_approval()
    {
        var id = fixture.NewTenant();
        await Admin<ApproveActivityCommand, Result>(new ApproveActivityCommand(id));

        var view = (await Admin<GetActivityAdminQuery, Result<ActivityAdminView>>(new GetActivityAdminQuery(id))).Value;

        view.Summary.Status.ShouldBe(ActivityStatus.Active);
        view.Subscription!.PlanCode.ShouldBe("TRIAL");
        view.Subscription.Status.ShouldBe(SubscriptionStatus.Trial);
        view.Subscription.PendingPlanCode.ShouldBeNull();
        view.Modules.Where(m => m.IsEnabled).Select(m => m.Code).ShouldContain("SALES");
        view.Modules.ShouldAllBe(m => m.Source == ModuleSource.Plan);
        view.ActiveMembers.ShouldBe(0);
    }

    [Fact]
    public async Task The_detail_of_a_pending_Activity_has_no_subscription_and_an_unknown_one_is_not_found()
    {
        var id = fixture.NewTenant();

        var pending = (await Admin<GetActivityAdminQuery, Result<ActivityAdminView>>(new GetActivityAdminQuery(id))).Value;
        var unknown = await Admin<GetActivityAdminQuery, Result<ActivityAdminView>>(new GetActivityAdminQuery(Guid.NewGuid()));

        pending.Subscription.ShouldBeNull();
        pending.Modules.ShouldBeEmpty();
        unknown.Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Plans_exclude_the_trial_plan()
    {
        var plans = (await Admin<ListPlansQuery, Result<IReadOnlyList<PlanSummary>>>(new ListPlansQuery())).Value;

        plans.Select(p => p.Code).ShouldBe(["BASIC_M", "BASIC_Y", "PRO_M", "PRO_Y", "STANDARD_M", "STANDARD_Y"]);
    }

    [Fact]
    public async Task Everything_here_is_for_platform_admins_only()
    {
        var id = fixture.NewTenant();

        var list = await As<ListActivitiesQuery, Result<PagedResult<ActivitySummary>>>(platformAdmin: false, new ListActivitiesQuery(null));
        var detail = await As<GetActivityAdminQuery, Result<ActivityAdminView>>(platformAdmin: false, new GetActivityAdminQuery(id));

        list.Error!.Code.ShouldBe("ROL-6");
        detail.Error!.Code.ShouldBe("ROL-6");
    }

    private Task<TResult> Admin<TRequest, TResult>(TRequest request) => As<TRequest, TResult>(platformAdmin: true, request);

    private async Task<TResult> As<TRequest, TResult>(bool platformAdmin, TRequest request)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication().AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) };
        if (platformAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "PlatformAdmin"));
        }

        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
    }
}
