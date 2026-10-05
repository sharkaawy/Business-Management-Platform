using Bmp.Application.Querying;
using Bmp.Infrastructure.Persistence;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>Paging, specifications, the query counter (R18, R20) and the transaction runner (AR-25, AR-27).</summary>
public sealed class QueryingTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenant = fixture.NewTenant();

    [Fact]
    public async Task Paging_returns_one_page_and_the_total_in_two_queries()
    {
        await Seed(7);
        var counter = new QueryCounter();
        var tenant = Tenant();
        await using var db = fixture.CreateWith(tenant, counter).Db;

        var page = await db.Probes.AsNoTracking()
            .Select(p => p.Name)
            .OrderBy(name => name)
            .ToPagedAsync(new PageRequest(page: 2, pageSize: 3));

        page.Items.ShouldBe(["P3", "P4", "P5"]);
        page.TotalCount.ShouldBe(7);
        page.TotalPages.ShouldBe(3);
        page.HasNext.ShouldBeTrue();
        counter.AssertAtMost(2);
    }

    [Fact]
    public async Task An_empty_list_costs_one_query()
    {
        var counter = new QueryCounter();
        await using var db = fixture.CreateWith(Tenant(fixture.NewTenant()), counter).Db;

        var page = await db.Probes.OrderBy(p => p.Name).ToPagedAsync(new PageRequest());

        page.Items.ShouldBeEmpty();
        page.TotalPages.ShouldBe(0);
        counter.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(0, 0, 1, 25)]
    [InlineData(-3, 1000, 1, 100)]
    [InlineData(4, 10, 4, 10)]
    public void Page_requests_are_clamped(int page, int size, int expectedPage, int expectedSize)
    {
        var request = new PageRequest(page, size);

        request.Page.ShouldBe(expectedPage);
        request.PageSize.ShouldBe(expectedSize);
    }

    [Fact]
    public void The_query_counter_fails_when_a_list_exceeds_its_budget()
    {
        var counter = new QueryCounter();
        counter.Commands.ShouldBeEmpty();
        counter.AssertAtMost(0);

        using var db = fixture.CreateWith(Tenant(), counter).Db;
        _ = db.Probes.ToList();
        _ = db.Probes.ToList();

        Should.Throw<Xunit.Sdk.XunitException>(() => counter.AssertAtMost(1));
    }

    [Fact]
    public async Task Specifications_compose_and_translate_to_SQL()
    {
        await Seed(5);
        await using var db = fixture.CreateWith(Tenant()).Db;

        var low = new Specification<Probe>(p => p.Name == "P0" || p.Name == "P1");
        var notP1 = new Specification<Probe>(p => p.Name != "P1");
        var p4 = new Specification<Probe>(p => p.Name == "P4");

        (await Names(db, low & notP1)).ShouldBe(["P0"]);
        (await Names(db, (low | p4) & notP1)).ShouldBe(["P0", "P4"]);
        (await Names(db, !(low | p4))).ShouldBe(["P2", "P3"]);
        (await Names(db, Specification<Probe>.All)).Count.ShouldBe(5);
    }

    [Fact]
    public async Task The_runner_commits_on_success()
    {
        await using var db = fixture.CreateWith(Tenant(), retry: true).Db;
        var runner = new TransactionRunner(db, new Bmp.Infrastructure.Auditing.AuditBuffer());

        await runner.RunAsync(async ct =>
        {
            db.Probes.Add(new Probe { Name = "committed" });
            await db.SaveChangesAsync(ct);
            return 0;
        });

        await using var check = fixture.CreateWith(Tenant()).Db;
        (await check.Probes.AnyAsync(p => p.Name == "committed")).ShouldBeTrue();
    }

    [Fact]
    public async Task The_runner_rolls_everything_back_when_the_work_throws()
    {
        await using var db = fixture.CreateWith(Tenant(), retry: true).Db;
        var runner = new TransactionRunner(db, new Bmp.Infrastructure.Auditing.AuditBuffer());

        await Should.ThrowAsync<InvalidOperationException>(() => runner.RunAsync<int>(async ct =>
        {
            db.Probes.Add(new Probe { Name = "rolled-back" });
            await db.SaveChangesAsync(ct);
            throw new InvalidOperationException("boom");
        }));

        await using var check = fixture.CreateWith(Tenant()).Db;
        (await check.Probes.AnyAsync(p => p.Name == "rolled-back")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_nested_run_joins_the_open_transaction()
    {
        await using var db = fixture.CreateWith(Tenant(), retry: true).Db;
        var runner = new TransactionRunner(db, new Bmp.Infrastructure.Auditing.AuditBuffer());

        await Should.ThrowAsync<InvalidOperationException>(() => runner.RunAsync<int>(async outer =>
        {
            await runner.RunAsync(async inner =>
            {
                db.Probes.Add(new Probe { Name = "inner" });
                await db.SaveChangesAsync(inner);
                return 0;
            }, cancellationToken: outer);

            throw new InvalidOperationException("outer fails after inner succeeded");
        }));

        await using var check = fixture.CreateWith(Tenant()).Db;
        (await check.Probes.AnyAsync(p => p.Name == "inner")).ShouldBeFalse();
    }

    private static async Task<List<string>> Names(TestDbContext db, Specification<Probe> spec) =>
        await db.Probes.Where(spec).OrderBy(p => p.Name).Select(p => p.Name).ToListAsync();

    private TenantContext Tenant(Guid? activity = null)
    {
        var tenant = new TenantContext();
        tenant.Begin(activity ?? _tenant);
        return tenant;
    }

    private async Task Seed(int count)
    {
        await using var db = fixture.CreateWith(Tenant()).Db;
        if (await db.Probes.AnyAsync())
        {
            return;
        }

        db.Probes.AddRange(Enumerable.Range(0, count).Select(i => new Probe { Name = $"P{i}" }));
        await db.SaveChangesAsync();
    }
}
