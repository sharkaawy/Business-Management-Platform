using Bmp.Domain.Numbering;
using Bmp.Infrastructure.Numbering;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>NUM-1..4, INV-3, R9: atomic, tenant-scoped, rollback-safe numbering.</summary>
public sealed class DocumentNumberTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenant = fixture.NewTenant();

    [Theory]
    [InlineData("INV-", 0, 6, 42L, "INV-000042")]
    [InlineData("INV-", 2026, 6, 7L, "INV-2026-000007")]
    [InlineData("TRF-", 0, 3, 12345L, "TRF-12345")]
    public void Numbers_are_formatted_with_prefix_year_and_padding(string prefix, int year, int padding, long number, string expected) =>
        DocumentSequence.Format(prefix, year, padding, number).ShouldBe(expected);

    [Fact]
    public async Task Numbers_start_at_one_and_increase()
    {
        await using var scope = await Begin();

        (await scope.Next(DocumentType.Invoice)).ShouldBe("INV-000001");
        (await scope.Next(DocumentType.Invoice)).ShouldBe("INV-000002");
        (await scope.Next(DocumentType.Payment)).ShouldBe("PAY-000001");
        await scope.Commit();
    }

    [Fact]
    public async Task Branch_series_and_year_have_separate_counters()
    {
        var branch = Guid.NewGuid();
        await using var scope = await Begin();

        (await scope.Next(DocumentType.SalesOrder, branch)).ShouldBe("SO-000001");
        (await scope.Next(DocumentType.SalesOrder, null)).ShouldBe("SO-000001");
        (await scope.Next(DocumentType.SalesOrder, branch, "B")).ShouldBe("SO-000001");
        (await scope.Next(DocumentType.SalesOrder, branch, year: 2026)).ShouldBe("SO-2026-000001");
        (await scope.Next(DocumentType.SalesOrder, branch)).ShouldBe("SO-000002");
        await scope.Commit();
    }

    [Fact]
    public async Task A_rollback_releases_the_number_so_gapless_sequences_stay_gapless()
    {
        await using (var first = await Begin())
        {
            (await first.Next(DocumentType.CreditNote)).ShouldBe("CN-000001");
            await first.Commit();
        }

        await using (var failed = await Begin())
        {
            (await failed.Next(DocumentType.CreditNote)).ShouldBe("CN-000002");
            await failed.Rollback();
        }

        await using var next = await Begin();
        (await next.Next(DocumentType.CreditNote)).ShouldBe("CN-000002");
        await next.Commit();
    }

    [Fact]
    public async Task Concurrent_allocations_never_duplicate_or_skip()
    {
        const int workers = 12;

        var numbers = await Task.WhenAll(Enumerable.Range(0, workers).Select(async _ =>
        {
            await using var scope = await Begin();
            var number = await scope.Next(DocumentType.Invoice);
            await scope.Commit();
            return number;
        }));

        numbers.Distinct().Count().ShouldBe(workers);
        numbers.Order().ShouldBe(Enumerable.Range(1, workers).Select(n => $"INV-{n:D6}"));
    }

    [Fact]
    public async Task Tenants_do_not_share_counters()
    {
        var other = fixture.NewTenant();

        await using var mine = await Begin();
        await using var theirs = await Begin(other);

        (await mine.Next(DocumentType.Expense)).ShouldBe("EXP-000001");
        (await theirs.Next(DocumentType.Expense)).ShouldBe("EXP-000001");
        await mine.Commit();
        await theirs.Commit();
    }

    [Fact]
    public async Task Allocation_outside_a_transaction_is_refused()
    {
        var tenant = new TenantContext();
        tenant.Begin(_tenant);
        var (db, _) = fixture.CreateWith(tenant);
        await using (db)
        {
            var service = new DocumentNumberService(db, tenant, fixture.User, fixture.Clock);

            await Should.ThrowAsync<InvalidOperationException>(() => service.NextAsync(DocumentType.Invoice));
        }
    }

    [Fact]
    public async Task Gapless_flag_follows_NUM_2()
    {
        await using (var scope = await Begin())
        {
            await scope.Next(DocumentType.Invoice);
            await scope.Next(DocumentType.Transfer);
            await scope.Commit();
        }

        await using var db = fixture.Create(_tenant).Db;
        var flags = await db.Set<DocumentSequence>().ToDictionaryAsync(s => s.DocumentType, s => s.IsGapless);
        flags[DocumentType.Invoice].ShouldBeTrue();
        flags[DocumentType.Transfer].ShouldBeFalse();
    }

    private async Task<Scope> Begin(Guid? activity = null)
    {
        var tenant = new TenantContext();
        tenant.Begin(activity ?? _tenant);
        var (db, _) = fixture.CreateWith(tenant);
        var transaction = await db.Database.BeginTransactionAsync();
        return new Scope(db, transaction, new DocumentNumberService(db, tenant, fixture.User, fixture.Clock));
    }

    private sealed class Scope(
        Persistence.TestDbContext db,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        DocumentNumberService service) : IAsyncDisposable
    {
        public Task<string> Next(DocumentType type, Guid? branch = null, string series = "", int year = 0) =>
            service.NextAsync(type, branch, series, year);

        public Task Commit() => transaction.CommitAsync();

        public Task Rollback() => transaction.RollbackAsync();

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await db.DisposeAsync();
        }
    }
}
