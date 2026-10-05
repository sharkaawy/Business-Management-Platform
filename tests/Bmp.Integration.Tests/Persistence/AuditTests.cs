using Bmp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>AUD-2, GEN-8, R25.</summary>
public sealed class AuditTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenant = fixture.NewTenant();

    [Fact]
    public async Task Changes_to_audited_entities_record_old_and_new_values_with_secrets_masked()
    {
        Guid id;
        await using (var db = fixture.Create(_tenant).Db)
        {
            var probe = new Probe { Name = "first", Secret = "s3cr3t", Price = Money.Of(5m) };
            db.Probes.Add(probe);
            await db.SaveChangesAsync();
            id = probe.Id;

            probe.Name = "second";
            probe.Secret = "n3w-s3cr3t";
            await db.SaveChangesAsync();
        }

        await using var check = fixture.Create(_tenant).Db;
        var entries = await check.AuditLogs
            .Where(a => a.ActivityId == _tenant && a.EntityId == id.ToString())
            .OrderBy(a => a.Id)
            .ToListAsync();

        entries.Select(e => e.Action).ShouldBe(["Probe.Created", "Probe.Updated"]);

        var created = entries[0];
        created.NewValues.ShouldNotBeNull();
        created.NewValues.ShouldContain("\"Name\":\"first\"");
        created.NewValues.ShouldContain("\"Price\":5");
        created.NewValues.ShouldNotContain("s3cr3t");
        created.UserId.ShouldBe(fixture.User.UserId);
        created.Actor.ShouldBe($"user:{fixture.User.UserId}");
        created.IpAddress.ShouldBe("10.0.0.7");
        created.CorrelationId.ShouldBe("corr-1");

        var updated = entries[1];
        updated.OldValues.ShouldBe("{\"Name\":\"first\",\"Secret\":\"***\"}");
        updated.NewValues.ShouldBe("{\"Name\":\"second\",\"Secret\":\"***\"}");
    }

    [Fact]
    public async Task Explicit_business_actions_are_written_by_the_next_save()
    {
        var (db, writer) = fixture.Create(_tenant);
        await using (db)
        {
            writer.Record("Invoice.Cancel", "Invoice", "INV-1", reason: "Customer request");
            await db.SaveChangesAsync();
        }

        await using var check = fixture.Create(_tenant).Db;
        var entry = await check.AuditLogs.SingleAsync(a => a.ActivityId == _tenant && a.Action == "Invoice.Cancel");
        entry.Reason.ShouldBe("Customer request");
        entry.EntityId.ShouldBe("INV-1");
    }

    [Fact]
    public async Task A_rolled_back_change_leaves_no_audit_entry()
    {
        var (db, _) = fixture.Create(_tenant);
        await using (db)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            db.Probes.Add(new Probe { Name = "rolled-back" });
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }

        await using var check = fixture.Create(_tenant).Db;
        (await check.AuditLogs.AnyAsync(a => a.ActivityId == _tenant && a.NewValues!.Contains("rolled-back"))).ShouldBeFalse();
    }

    [Fact]
    public async Task A_failed_save_keeps_buffered_entries_for_the_retry_and_writes_them_once()
    {
        var (db, writer) = fixture.Create(_tenant);
        await using (db)
        {
            writer.Record("Probe.Import", reason: "retry-check");
            var probe = new Probe { Name = new string('x', 101) }; // exceeds nvarchar(100)
            db.Probes.Add(probe);

            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());

            probe.Name = "fixed";
            await db.SaveChangesAsync();
        }

        await using var check = fixture.Create(_tenant).Db;
        (await check.AuditLogs.CountAsync(a => a.ActivityId == _tenant && a.Reason == "retry-check")).ShouldBe(1);
        (await check.AuditLogs.CountAsync(a => a.ActivityId == _tenant && a.Action == "Probe.Created")).ShouldBe(1);
    }
}
