using Bmp.Domain.Common;
using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Persistence;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>GEN-2, ISO-4, E-2, E-6, D4, R2 — gate G1: "a raw cross-tenant insert fails at the database level".</summary>
public sealed class CompositeForeignKeyTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private const int ForeignKeyViolation = 547;

    private readonly Guid _tenantA = fixture.NewTenant();
    private readonly Guid _tenantB = fixture.NewTenant();

    [Fact]
    public void Every_FK_between_tenant_tables_is_composite_on_ActivityId_in_the_test_model()
    {
        using var db = fixture.Create(null).Db;
        AssertTenantForeignKeys(db.Model);
        db.Model.FindEntityType(typeof(ProbeItem))!.GetForeignKeys().ShouldNotBeEmpty();
    }

    [Fact]
    public void Every_FK_between_tenant_tables_is_composite_on_ActivityId_in_the_production_model()
    {
        using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=unused").Options,
            new TenantContext(), new FakeUser(), new FakeClock(), new AuditBuffer(), new FakeRequest());

        AssertTenantForeignKeys(db.Model);
    }

    [Fact]
    public void Foreign_keys_do_not_cascade_unless_configured_explicitly()
    {
        using var db = fixture.Create(null).Db;

        ForeignKey<ProbeItem, ProbeOwner>(db).DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
        ForeignKey<ProbeOwner, ProbeOwner>(db).DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
        ForeignKey<ProbeItem, Bmp.Domain.Platform.Activity>(db).DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
        ForeignKey<ProbeLine, ProbeOwner>(db).DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
    }

    [Fact]
    public async Task Raw_SQL_insert_referencing_another_tenants_row_is_rejected_by_SQL_Server()
    {
        var ownerOfA = await AddOwner(_tenantA, "owner-a");

        await using var db = fixture.Create(_tenantB).Db;
        var error = await Should.ThrowAsync<SqlException>(() => InsertItemRaw(db, activityId: _tenantB, ownerId: ownerOfA));
        error.Number.ShouldBe(ForeignKeyViolation);
    }

    [Fact]
    public async Task Raw_SQL_insert_claiming_the_owners_tenant_is_still_rejected_when_mixed()
    {
        // The item says tenant A, the owner belongs to B: the pair (A, ownerOfB) does not exist.
        var ownerOfB = await AddOwner(_tenantB, "owner-b");

        await using var db = fixture.Create(_tenantA).Db;
        var error = await Should.ThrowAsync<SqlException>(() => InsertItemRaw(db, activityId: _tenantA, ownerId: ownerOfB));
        error.Number.ShouldBe(ForeignKeyViolation);
    }

    [Fact]
    public async Task Raw_SQL_insert_within_one_tenant_succeeds()
    {
        var ownerOfA = await AddOwner(_tenantA, "owner-a2");

        await using var db = fixture.Create(_tenantA).Db;
        (await InsertItemRaw(db, activityId: _tenantA, ownerId: ownerOfA)).ShouldBe(1);
    }

    [Fact]
    public async Task Self_reference_across_tenants_is_rejected()
    {
        var parentOfA = await AddOwner(_tenantA, "parent-a");

        await using var db = fixture.Create(_tenantB).Db;
        var error = await Should.ThrowAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO core.ProbeOwner (Id, ActivityId, Name, ParentId, CreatedAtUtc, CreatedBy)
            VALUES ({Guid.NewGuid()}, {_tenantB}, 'child-b', {parentOfA}, SYSUTCDATETIME(), {Guid.NewGuid()})
            """));
        error.Number.ShouldBe(ForeignKeyViolation);
    }

    [Fact]
    public async Task EF_relationships_within_a_tenant_save_and_stamp_both_sides()
    {
        Guid ownerId;
        await using (var db = fixture.Create(_tenantA).Db)
        {
            var owner = new ProbeOwner { Name = "with-items" };
            owner.Items.Add(new ProbeItem());
            owner.Items.Add(new ProbeItem());
            db.ProbeOwners.Add(owner);
            await db.SaveChangesAsync();
            ownerId = owner.Id;
        }

        await using var check = fixture.Create(_tenantA).Db;
        var items = await check.ProbeItems.Where(i => i.OwnerId == ownerId).ToListAsync();
        items.Count.ShouldBe(2);
        items.ShouldAllBe(i => i.ActivityId == _tenantA);
    }

    [Fact]
    public async Task Deleting_a_referenced_row_is_blocked_and_explicit_cascades_still_cascade()
    {
        Guid ownerId;
        await using (var db = fixture.Create(_tenantA).Db)
        {
            var owner = new ProbeOwner { Name = "referenced" };
            owner.Items.Add(new ProbeItem());
            db.ProbeOwners.Add(owner);
            await db.SaveChangesAsync();
            ownerId = owner.Id;
        }

        await using (var db = fixture.Create(_tenantA).Db)
        {
            var owner = await db.ProbeOwners.SingleAsync(o => o.Id == ownerId);
            db.ProbeOwners.Remove(owner);
            var error = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
            error.InnerException.ShouldBeOfType<SqlException>().Number.ShouldBe(ForeignKeyViolation);
        }

        Guid draftId;
        await using (var db = fixture.Create(_tenantA).Db)
        {
            var draft = new ProbeOwner { Name = "draft" };
            db.ProbeOwners.Add(draft);
            await db.SaveChangesAsync();
            db.ProbeLines.Add(new ProbeLine { OwnerId = draft.Id });
            await db.SaveChangesAsync();
            draftId = draft.Id;

            db.ProbeOwners.Remove(draft);
            await db.SaveChangesAsync();
        }

        await using var check = fixture.Create(_tenantA).Db;
        (await check.ProbeLines.AnyAsync(l => l.OwnerId == draftId)).ShouldBeFalse();
    }

    internal static void AssertTenantForeignKeys(IModel model)
    {
        var offenders = model.GetEntityTypes()
            .SelectMany(t => t.GetForeignKeys())
            .Where(fk => IsTenant(fk.DeclaringEntityType) && IsTenant(fk.PrincipalEntityType))
            .Where(fk => fk.Properties.Count != 2
                || fk.Properties[0].Name != nameof(TenantEntity.ActivityId)
                || fk.PrincipalKey.Properties.Select(p => p.Name).SequenceEqual([nameof(TenantEntity.ActivityId), nameof(Entity.Id)]) is false)
            .Select(fk => $"{fk.DeclaringEntityType.DisplayName()}({string.Join(", ", fk.Properties.Select(p => p.Name))}) → {fk.PrincipalEntityType.DisplayName()}")
            .ToList();

        offenders.ShouldBeEmpty();

        static bool IsTenant(IReadOnlyEntityType type) => typeof(TenantEntity).IsAssignableFrom(type.ClrType);
    }

    private static IForeignKey ForeignKey<TDependent, TPrincipal>(TestDbContext db) =>
        db.Model.FindEntityType(typeof(TDependent))!.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(TPrincipal));

    private static Task<int> InsertItemRaw(TestDbContext db, Guid activityId, Guid ownerId) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO core.ProbeItem (Id, ActivityId, OwnerId, CreatedAtUtc, CreatedBy)
            VALUES ({Guid.NewGuid()}, {activityId}, {ownerId}, SYSUTCDATETIME(), {Guid.NewGuid()})
            """);

    private async Task<Guid> AddOwner(Guid tenant, string name)
    {
        await using var db = fixture.Create(tenant).Db;
        var owner = new ProbeOwner { Name = name };
        db.ProbeOwners.Add(owner);
        await db.SaveChangesAsync();
        return owner.Id;
    }
}
