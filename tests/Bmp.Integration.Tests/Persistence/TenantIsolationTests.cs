using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ISO-1, GEN-1, GEN-3, GEN-8, D4, D8, R1 (DbContext layer; composite FKs follow in 1.4).</summary>
public sealed class TenantIsolationTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenantA = fixture.NewTenant();
    private readonly Guid _tenantB = fixture.NewTenant();

    [Fact]
    public async Task Query_returns_only_the_current_tenants_rows()
    {
        await AddProbe(_tenantA, "a");
        await AddProbe(_tenantB, "b");

        await using var a = fixture.Create(_tenantA).Db;
        (await a.Probes.Select(p => p.Name).ToListAsync()).ShouldBe(["a"]);

        await using var b = fixture.Create(_tenantB).Db;
        (await b.Probes.Select(p => p.Name).ToListAsync()).ShouldBe(["b"]);
    }

    [Fact]
    public async Task Lookup_by_id_of_another_tenant_returns_nothing()
    {
        var id = await AddProbe(_tenantA, "a");

        await using var b = fixture.Create(_tenantB).Db;
        (await b.Probes.FirstOrDefaultAsync(p => p.Id == id)).ShouldBeNull();
    }

    [Fact]
    public async Task Query_without_a_tenant_fails_closed()
    {
        await using var db = fixture.Create(null).Db;

        await Should.ThrowAsync<TenantContextMissingException>(() => db.Probes.ToListAsync());
    }

    [Fact]
    public async Task Write_without_a_tenant_fails_closed()
    {
        await using var db = fixture.Create(null).Db;
        db.Probes.Add(new Probe { Name = "x" });

        await Should.ThrowAsync<TenantContextMissingException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Insert_stamps_tenant_and_creation_fields()
    {
        var id = await AddProbe(_tenantA, "a");

        await using var db = fixture.Create(_tenantA).Db;
        var probe = await db.Probes.SingleAsync(p => p.Id == id);

        probe.ActivityId.ShouldBe(_tenantA);
        probe.Id.ShouldNotBe(Guid.Empty);
        probe.CreatedAtUtc.ShouldBe(fixture.Clock.UtcNow.UtcDateTime);
        probe.CreatedAtUtc.Kind.ShouldBe(DateTimeKind.Utc);
        probe.CreatedBy.ShouldBe(fixture.User.UserId);
        probe.UpdatedAtUtc.ShouldBeNull();
    }

    [Fact]
    public async Task Insert_for_another_tenant_is_rejected()
    {
        await using var db = fixture.Create(_tenantA).Db;
        var probe = new Probe { Name = "x" };
        db.Probes.Add(probe);
        db.Entry(probe).Property(nameof(TenantEntity.ActivityId)).CurrentValue = _tenantB;

        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Moving_a_row_to_another_tenant_is_rejected()
    {
        var id = await AddProbe(_tenantA, "a");

        await using var db = fixture.Create(_tenantA).Db;
        var probe = await db.Probes.SingleAsync(p => p.Id == id);

        // ActivityId is part of the (ActivityId, Id) key, so EF refuses the change before SaveChanges;
        // GuardTenant is the second line for rows attached by hand.
        Should.Throw<InvalidOperationException>(
            () => db.Entry(probe).Property(nameof(TenantEntity.ActivityId)).CurrentValue = _tenantB);
    }

    [Fact]
    public async Task Deleting_another_tenants_row_through_an_attached_stub_is_rejected()
    {
        var id = await AddProbe(_tenantA, "a");

        await using (var b = fixture.Create(_tenantB).Db)
        {
            var stub = new Probe();
            b.Entry(stub).Property(nameof(Entity.Id)).CurrentValue = id;
            b.Attach(stub);
            b.Probes.Remove(stub);

            await Should.ThrowAsync<InvalidOperationException>(() => b.SaveChangesAsync());
        }

        await using var a = fixture.Create(_tenantA).Db;
        (await a.Probes.AnyAsync(p => p.Id == id)).ShouldBeTrue();
    }

    [Fact]
    public async Task Update_stamps_update_fields_and_keeps_creation_fields()
    {
        var id = await AddProbe(_tenantA, "a");
        var created = fixture.Clock.UtcNow.UtcDateTime;
        var later = fixture.Clock.UtcNow.AddMinutes(5);

        await using (var db = fixture.Create(_tenantA).Db)
        {
            var probe = await db.Probes.SingleAsync(p => p.Id == id);
            probe.Name = "a2";
            var original = fixture.Clock.UtcNow;
            fixture.Clock.UtcNow = later;
            try
            {
                await db.SaveChangesAsync();
            }
            finally
            {
                fixture.Clock.UtcNow = original;
            }
        }

        await using var check = fixture.Create(_tenantA).Db;
        var saved = await check.Probes.SingleAsync(p => p.Id == id);
        saved.CreatedAtUtc.ShouldBe(created);
        saved.UpdatedAtUtc.ShouldBe(later.UtcDateTime);
        saved.UpdatedBy.ShouldBe(fixture.User.UserId);
    }

    [Fact]
    public async Task Values_round_trip_with_their_precision()
    {
        Guid id;
        await using (var db = fixture.Create(_tenantA).Db)
        {
            var probe = new Probe
            {
                Name = "v",
                Price = Money.Of(12.345m),
                UnitCost = Cost.Of(1.234567m),
                Stock = Quantity.Of(7.125m),
                SeenAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc),
            };
            db.Probes.Add(probe);
            await db.SaveChangesAsync();
            id = probe.Id;
        }

        await using var check = fixture.Create(_tenantA).Db;
        var saved = await check.Probes.SingleAsync(p => p.Id == id);
        saved.Price.ShouldBe(Money.Of(12.345m));
        saved.UnitCost.ShouldBe(Cost.Of(1.234567m));
        saved.Stock.ShouldBe(Quantity.Of(7.125m));
        saved.SeenAtUtc!.Value.Kind.ShouldBe(DateTimeKind.Utc);
        saved.SeenAtUtc.Value.Millisecond.ShouldBe(678);
    }

    [Fact]
    public async Task Local_times_are_refused()
    {
        await using var db = fixture.Create(_tenantA).Db;
        db.Probes.Add(new Probe { Name = "t", SeenAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local) });

        var error = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        error.InnerException.ShouldBeOfType<InvalidOperationException>().Message.ShouldContain("D8");
    }

    [Fact]
    public async Task Concurrent_edits_are_detected_by_row_version()
    {
        // GEN-9, AR-28
        var id = await AddProbe(_tenantA, "rv");

        await using var first = fixture.Create(_tenantA).Db;
        await using var second = fixture.Create(_tenantA).Db;
        var a = await first.Probes.SingleAsync(p => p.Id == id);
        var b = await second.Probes.SingleAsync(p => p.Id == id);

        a.Name = "first wins";
        await first.SaveChangesAsync();

        b.Name = "second loses";
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    private async Task<Guid> AddProbe(Guid tenant, string name)
    {
        await using var db = fixture.Create(tenant).Db;
        var probe = new Probe { Name = name, Price = Money.Of(1m) };
        db.Probes.Add(probe);
        await db.SaveChangesAsync();
        return probe.Id;
    }
}
