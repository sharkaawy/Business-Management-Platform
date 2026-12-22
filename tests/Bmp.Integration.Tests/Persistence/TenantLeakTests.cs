using Bmp.Application.Abstractions;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Numbering;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Numbering;
using Bmp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// The tenant-leak harness (ISO-1..4, R1, R2). Derive one class per tenant entity: supply a valid row for a
/// tenant and the base class proves tenant B can neither read, list, update nor delete it, and that no tenant means
/// no data. <see cref="TenantLeakCoverageTests"/> fails when a tenant entity has no derived class, so a new
/// entity cannot ship without its leak tests.
/// </summary>
public abstract class TenantLeakTests<TEntity>(DbFixture fixture) : IClassFixture<DbFixture>
    where TEntity : TenantEntity
{
    private readonly Guid _tenantA = fixture.NewTenant();
    private readonly Guid _tenantB = fixture.NewTenant();

    protected DbFixture Fixture { get; } = fixture;

    /// <summary>Creates a valid row (and whatever it needs) in <paramref name="tenant"/> and returns its Id.</summary>
    protected abstract Task<Guid> SeedAsync(Guid tenant);

    [Fact]
    public async Task The_owner_tenant_sees_its_row_stamped_with_its_own_tenant()
    {
        var id = await SeedAsync(_tenantA);

        await using var db = Fixture.Create(_tenantA).Db;
        var row = await db.Set<TEntity>().AsNoTracking().SingleAsync(e => e.Id == id);
        row.ActivityId.ShouldBe(_tenantA);
    }

    [Fact]
    public async Task Another_tenant_cannot_read_the_row_by_id_or_in_a_list()
    {
        var id = await SeedAsync(_tenantA);

        await using var db = Fixture.Create(_tenantB).Db;
        (await db.Set<TEntity>().AsNoTracking().AnyAsync(e => e.Id == id)).ShouldBeFalse();
        (await db.Set<TEntity>().AsNoTracking().Select(e => e.Id).ToListAsync()).ShouldNotContain(id);
        (await db.Set<TEntity>().FindAsync(id)).ShouldBeNull();
    }

    [Fact]
    public async Task Another_tenant_cannot_update_the_row_through_an_attached_stub()
    {
        var id = await SeedAsync(_tenantA);

        await using var db = Fixture.Create(_tenantB).Db;
        var stub = Stub(db, id);
        db.Entry(stub).State = EntityState.Modified;

        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Another_tenant_cannot_delete_the_row_through_an_attached_stub()
    {
        var id = await SeedAsync(_tenantA);

        await using (var db = Fixture.Create(_tenantB).Db)
        {
            db.Remove(Stub(db, id));
            await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using var check = Fixture.Create(_tenantA).Db;
        (await check.Set<TEntity>().AnyAsync(e => e.Id == id)).ShouldBeTrue();
    }

    [Fact]
    public async Task Without_a_tenant_nothing_is_readable()
    {
        await SeedAsync(_tenantA);

        await using var db = Fixture.Create(null).Db;
        await Should.ThrowAsync<TenantContextMissingException>(() => db.Set<TEntity>().ToListAsync());
    }

    [Fact]
    public void Every_foreign_key_to_another_tenant_table_includes_the_tenant()
    {
        using var db = Fixture.Create(null).Db;
        var entity = db.Model.FindEntityType(typeof(TEntity))!;

        foreach (var fk in entity.GetForeignKeys().Where(f => typeof(TenantEntity).IsAssignableFrom(f.PrincipalEntityType.ClrType)))
        {
            fk.Properties.Select(p => p.Name).ShouldContain(nameof(TenantEntity.ActivityId), $"FK to {fk.PrincipalEntityType.ClrType.Name}");
        }
    }

    private static TEntity Stub(DbContext db, Guid id)
    {
        var stub = (TEntity)Activator.CreateInstance(typeof(TEntity), nonPublic: true)!;
        db.Entry(stub).Property(nameof(Entity.Id)).CurrentValue = id;
        db.Attach(stub);
        return stub;
    }

    private protected async Task<Guid> SaveAsync(Guid tenant, Func<TestDbContext, Task<Guid>> build)
    {
        await using var db = Fixture.Create(tenant).Db;
        var id = await build(db);
        await db.SaveChangesAsync();
        return id;
    }
}

/// <summary>Every tenant entity in the production model has a leak-test class (or is excused here, with a reason).</summary>
public sealed class TenantLeakCoverageTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private static readonly Dictionary<Type, string> Excused = [];

    [Fact]
    public void Every_tenant_entity_has_a_leak_test_class()
    {
        using var db = fixture.Create(null).Db;
        var tenantEntities = db.Model.GetEntityTypes()
            .Select(t => t.ClrType)
            .Where(t => typeof(TenantEntity).IsAssignableFrom(t) && t.Namespace?.StartsWith("Bmp.Domain", StringComparison.Ordinal) == true)
            .ToList();

        var covered = typeof(TenantLeakCoverageTests).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition() == typeof(TenantLeakTests<>))
            .Select(t => t.BaseType!.GetGenericArguments()[0])
            .ToHashSet();

        tenantEntities.Where(t => !covered.Contains(t) && !Excused.ContainsKey(t)).Select(t => t.FullName).ShouldBeEmpty();
        tenantEntities.ShouldNotBeEmpty();
    }
}

public sealed class RoleLeakTests(DbFixture fixture) : TenantLeakTests<Role>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var role = NewRole();
        db.Add(role);
        return Task.FromResult(role.Id);
    });

    internal static Role NewRole() => Role.CreateCustom($"L-{Guid.NewGuid().ToString("N")[..12]}", "Leak", null, null);
}

public sealed class RolePermissionLeakTests(DbFixture fixture) : TenantLeakTests<RolePermission>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var role = RoleLeakTests.NewRole();
        role.Grant(Permissions.Invoices.View);
        await SaveAsync(tenant, db =>
        {
            db.Add(role);
            return Task.FromResult(role.Id);
        });

        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<RolePermission>().Where(p => p.RoleId == role.Id).Select(p => p.Id).SingleAsync();
    }
}

public sealed class ActivityMembershipLeakTests(DbFixture fixture) : TenantLeakTests<ActivityMembership>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var userId = await Fixture.NewUser();
        return await SaveAsync(tenant, db =>
        {
            var membership = ActivityMembership.Member(userId, BranchScope.All);
            db.Add(membership);
            return Task.FromResult(membership.Id);
        });
    }
}

public sealed class ActivityMembershipRoleLeakTests(DbFixture fixture) : TenantLeakTests<ActivityMembershipRole>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var userId = await Fixture.NewUser();
        var membershipId = await SaveAsync(tenant, db =>
        {
            var role = RoleLeakTests.NewRole();
            var membership = ActivityMembership.Member(userId, BranchScope.All);
            db.AddRange(role, membership);
            membership.AssignRole(role.Id, Fixture.Clock.UtcNow.UtcDateTime, Fixture.User.UserId);
            return Task.FromResult(membership.Id);
        });

        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<ActivityMembershipRole>().Where(r => r.MembershipId == membershipId).Select(r => r.Id).SingleAsync();
    }
}

public sealed class ActivityModuleLeakTests(DbFixture fixture) : TenantLeakTests<ActivityModule>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var module = ActivityModule.Enabled(ModuleCodes.Sales, ModuleSource.System);
        db.Add(module);
        return Task.FromResult(module.Id);
    });
}

public sealed class InvitationLeakTests(DbFixture fixture) : TenantLeakTests<Invitation>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant) => (await SeedInvitationAsync(tenant)).InvitationId;

    internal async Task<(Guid InvitationId, Guid RoleId)> SeedInvitationAsync(Guid tenant)
    {
        Guid roleId = Guid.Empty;
        var invitationId = await SaveAsync(tenant, db =>
        {
            var role = RoleLeakTests.NewRole();
            db.Add(role);
            roleId = role.Id;
            var invitation = Invitation.Create(
                $"{Guid.NewGuid():N}@test.local",
                InvitationTokens(),
                Fixture.Clock.UtcNow.UtcDateTime.AddDays(7),
                BranchScope.All,
                [role.Id]);
            db.Add(invitation);
            return Task.FromResult(invitation.Id);
        });
        return (invitationId, roleId);
    }

    private static byte[] InvitationTokens() => Application.Invitations.InvitationTokens.Generate(Guid.NewGuid()).Hash;
}

public sealed class InvitationRoleLeakTests(DbFixture fixture) : TenantLeakTests<InvitationRole>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (invitationId, _) = await new InvitationLeakTests(Fixture).SeedInvitationAsync(tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<InvitationRole>().Where(r => r.InvitationId == invitationId).Select(r => r.Id).SingleAsync();
    }
}

public sealed class DocumentSequenceLeakTests(DbFixture fixture) : TenantLeakTests<DocumentSequence>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var scope = new TenantContext();
        scope.Begin(tenant);
        var (db, _) = Fixture.CreateWith(scope);
        await using (db)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await new DocumentNumberService(db, scope, Fixture.User, Fixture.Clock).NextAsync(DocumentType.Invoice, series: Guid.NewGuid().ToString("N")[..8]);
            await transaction.CommitAsync();
        }

        await using var read = Fixture.Create(tenant).Db;
        return await read.Set<DocumentSequence>().OrderByDescending(s => s.CreatedAtUtc).Select(s => s.Id).FirstAsync();
    }
}

public sealed class SubscriptionLeakTests(DbFixture fixture) : TenantLeakTests<Subscription>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, async db =>
    {
        var plan = await db.Set<Plan>().FirstAsync(p => p.IsTrial);
        var start = Fixture.Clock.UtcNow.UtcDateTime;
        var subscription = Subscription.Start(plan.Id, true, start, start.AddDays(14), false);
        db.Add(subscription);
        return subscription.Id;
    });
}

public sealed class ActivityLimitOverrideLeakTests(DbFixture fixture) : TenantLeakTests<ActivityLimitOverride>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var limit = ActivityLimitOverride.Create(LimitKeys.MaxUsers, 50, "Leak test", null);
        db.Add(limit);
        return Task.FromResult(limit.Id);
    });
}

public sealed class BranchLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Branch>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var branch = Bmp.Domain.Core.Branch.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, null, null, null);
        db.Add(branch);
        return Task.FromResult(branch.Id);
    });
}

public sealed class WarehouseLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Warehouse>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var branch = Bmp.Domain.Core.Branch.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, null, null, null);
        db.Add(branch); // the key is assigned when the entity is tracked
        var warehouse = Bmp.Domain.Core.Warehouse.Create(branch.Id, $"WH-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null);
        db.Add(warehouse);
        return Task.FromResult(warehouse.Id);
    });
}

public sealed class WarehouseLocationLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.WarehouseLocation>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var warehouseId = await SaveAsync(tenant, db =>
        {
            var branch = Bmp.Domain.Core.Branch.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, null, null, null);
            db.Add(branch);
            var warehouse = Bmp.Domain.Core.Warehouse.Create(branch.Id, $"WH-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null);
            db.Add(warehouse);
            warehouse.AddLocation("A1", "Shelf A1");
            return Task.FromResult(warehouse.Id);
        });

        await using var read = Fixture.Create(tenant).Db;
        return await read.Set<Bmp.Domain.Core.WarehouseLocation>().Where(l => l.WarehouseId == warehouseId).Select(l => l.Id).SingleAsync();
    }
}

public sealed class ActivityMembershipBranchLeakTests(DbFixture fixture) : TenantLeakTests<ActivityMembershipBranch>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var userId = await Fixture.NewUser();
        return await SaveAsync(tenant, db =>
        {
            var branch = Bmp.Domain.Core.Branch.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, null, null, null);
            var membership = ActivityMembership.Member(userId, BranchScope.Assigned);
            db.AddRange(branch, membership);
            var link = ActivityMembershipBranch.Create(membership.Id, branch.Id);
            db.Add(link);
            return Task.FromResult(link.Id);
        });
    }
}
public sealed class UnitLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Unit>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var unit = Bmp.Domain.Core.Unit.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, false);
        db.Add(unit);
        return Task.FromResult(unit.Id);
    });
}

public sealed class CategoryLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Category>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var category = Bmp.Domain.Core.Category.Create(null, null, "Leak", null);
        db.Add(category);
        return Task.FromResult(category.Id);
    });
}

public sealed class TaxLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Tax>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var tax = Bmp.Domain.Core.Tax.CreateCustom($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, Bmp.Domain.Platform.TaxType.Standard, 5m, new DateOnly(2025, 1, 1)).Value;
        db.Add(tax);
        return Task.FromResult(tax.Id);
    });
}

public sealed class TaxExemptionReasonLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.TaxExemptionReason>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var reason = Bmp.Domain.Core.TaxExemptionReason.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null);
        db.Add(reason);
        return Task.FromResult(reason.Id);
    });
}

public sealed class TaxRateVersionLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.TaxRateVersion>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var taxId = await SaveAsync(tenant, db =>
        {
            var tax = Bmp.Domain.Core.Tax.CreateCustom($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, Bmp.Domain.Platform.TaxType.Standard, 5m, new DateOnly(2025, 1, 1)).Value;
            db.Add(tax);
            return Task.FromResult(tax.Id);
        });

        await using var read = Fixture.Create(tenant).Db;
        return await read.Set<Bmp.Domain.Core.TaxRateVersion>().Where(r => r.TaxId == taxId).Select(r => r.Id).SingleAsync();
    }
}

public sealed class CustomerLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Customer>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var customer = Bmp.Domain.Core.Customer.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", Bmp.Domain.Core.CustomerType.Business,
            new Bmp.Domain.Core.PartyDetails("Leak", null, null, null, null, null, null, null), null, null);
        db.Add(customer);
        return Task.FromResult(customer.Id);
    });
}

public sealed class SupplierLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Supplier>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var supplier = Bmp.Domain.Core.Supplier.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}",
            new Bmp.Domain.Core.PartyDetails("Leak", null, null, null, null, null, null, null), null, null);
        db.Add(supplier);
        return Task.FromResult(supplier.Id);
    });
}

public sealed class ProductLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Product>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var product = Seed(db);
        return Task.FromResult(product.Id);
    });

    internal static Bmp.Domain.Core.Product Seed(DbContext db)
    {
        var unit = Bmp.Domain.Core.Unit.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, false);
        db.Set<Bmp.Domain.Core.Unit>().Add(unit);
        var product = Bmp.Domain.Core.Product.Create(
            new Bmp.Domain.Core.ProductDetails(null, "Leak", null, Bmp.Domain.Core.ProductType.Goods, null, null, false, null), unit.Id, null).Value;
        product.SetPrice(unit.Id, Money.Of(1m), null);
        db.Set<Bmp.Domain.Core.Product>().Add(product);
        return product;
    }
}

public sealed class ProductUnitLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.ProductUnit>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var productId = await SaveAsync(tenant, db => Task.FromResult(ProductLeakTests.Seed(db).Id));
        await using var read = Fixture.Create(tenant).Db;
        return await read.Set<Bmp.Domain.Core.ProductUnit>().Where(u => u.ProductId == productId).Select(u => u.Id).SingleAsync();
    }
}

public sealed class ProductPriceLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.ProductPrice>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var productId = await SaveAsync(tenant, db => Task.FromResult(ProductLeakTests.Seed(db).Id));
        await using var read = Fixture.Create(tenant).Db;
        return await read.Set<Bmp.Domain.Core.ProductPrice>().Where(p => p.ProductId == productId).Select(p => p.Id).SingleAsync();
    }
}

public sealed class ActivitySettingsLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.ActivitySettings>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var settings = Bmp.Domain.Core.ActivitySettings.CreateDefault();
        db.Add(settings);
        return Task.FromResult(settings.Id);
    });
}

public sealed class AttachmentLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Core.Attachment>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var attachment = Bmp.Domain.Core.Attachment.Create(
            Bmp.Domain.Core.AttachmentOwnerType.Product, Guid.NewGuid(), "leak.pdf", "application/pdf", 1, "x/y", new byte[32]);
        db.Add(attachment);
        return Task.FromResult(attachment.Id);
    });
}

/// <summary>Stock rows are written only by StockPostingService; the leak tests seed them with SQL, as the service does.</summary>
internal static class StockLeakSeed
{
    public static async Task<(Guid Branch, Guid Warehouse, Guid Product)> ParentsAsync(DbFixture fixture, Guid tenant)
    {
        await using var db = fixture.Create(tenant).Db;
        var branch = Bmp.Domain.Core.Branch.Create($"LK-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, null, null, null);
        db.Add(branch);
        var warehouse = Bmp.Domain.Core.Warehouse.Create(branch.Id, $"WH-{Guid.NewGuid().ToString("N")[..8]}", "Leak", null);
        db.Add(warehouse);
        var product = ProductLeakTests.Seed(db);
        await db.SaveChangesAsync();
        return (branch.Id, warehouse.Id, product.Id);
    }

    public static async Task<Guid> BalanceAsync(DbFixture fixture, Guid tenant)
    {
        var (_, warehouse, product) = await ParentsAsync(fixture, tenant);
        var id = Guid.NewGuid();
        await using var db = fixture.Create(tenant).Db;
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [inventory].[StockBalance] ([Id],[ActivityId],[WarehouseId],[ProductId],[LocationId],[Quantity],[ReservedQuantity],[LastMovementAtUtc],[CreatedAtUtc],[CreatedBy]) " +
            "VALUES ({0},{1},{2},{3},NULL,1,0,SYSUTCDATETIME(),SYSUTCDATETIME(),{4})", id, tenant, warehouse, product, Guid.NewGuid());
        return id;
    }
}

public sealed class StockBalanceLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockBalance>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => StockLeakSeed.BalanceAsync(Fixture, tenant);
}

public sealed class StockValuationLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockValuation>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (_, warehouse, product) = await StockLeakSeed.ParentsAsync(Fixture, tenant);
        var id = Guid.NewGuid();
        await using var db = Fixture.Create(tenant).Db;
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [inventory].[StockValuation] ([Id],[ActivityId],[WarehouseId],[ProductId],[Quantity],[TotalValue],[AverageCost],[CreatedAtUtc],[CreatedBy]) " +
            "VALUES ({0},{1},{2},{3},1,1,1,SYSUTCDATETIME(),{4})", id, tenant, warehouse, product, Guid.NewGuid());
        return id;
    }
}

public sealed class StockMovementLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockMovement>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (branch, warehouse, product) = await StockLeakSeed.ParentsAsync(Fixture, tenant);
        var id = Guid.NewGuid();
        await using var db = Fixture.Create(tenant).Db;
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [inventory].[StockMovement] ([Id],[ActivityId],[BranchId],[WarehouseId],[LocationId],[ProductId],[MovementType],[Direction],[Quantity],[UnitCost],[TotalCost]," +
            "[BalanceBefore],[BalanceAfter],[AverageCostBefore],[AverageCostAfter],[ReferenceType],[ReferenceId],[DocumentDate],[OccurredAtUtc],[CreatedAtUtc],[CreatedBy]) " +
            "VALUES ({0},{1},{2},{3},NULL,{4},'PurchaseReceipt',1,1,1,1,0,1,0,1,'PurchaseInvoice',{5},'2026-10-06',SYSUTCDATETIME(),SYSUTCDATETIME(),{6})",
            id, tenant, branch, warehouse, product, Guid.NewGuid(), Guid.NewGuid());
        return id;
    }
}

internal static class AdjustmentLeakSeed
{
    public static async Task<Guid> AdjustmentAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, warehouse, product) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var unit = await db.Set<Bmp.Domain.Core.ProductUnit>().Where(u => u.ProductId == product).Select(u => u.UnitId).SingleAsync();
        var line = new Bmp.Domain.Inventory.AdjustmentLineInput(product, null, unit, 1m, -1m, null, null);
        var adjustment = Bmp.Domain.Inventory.StockAdjustment.Create(
            $"ADJ-{Guid.NewGuid().ToString("N")[..8]}", branch, warehouse, Bmp.Domain.Inventory.AdjustmentKind.Adjustment,
            Bmp.Domain.Inventory.AdjustmentReason.Loss, null, [line]).Value;
        db.Add(adjustment);
        await db.SaveChangesAsync();
        return adjustment.Id;
    }
}

public sealed class StockAdjustmentLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockAdjustment>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => AdjustmentLeakSeed.AdjustmentAsync(Fixture, tenant);
}

public sealed class StockAdjustmentItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockAdjustmentItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var adjustment = await AdjustmentLeakSeed.AdjustmentAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Inventory.StockAdjustmentItem>().Where(i => i.AdjustmentId == adjustment).Select(i => i.Id).SingleAsync();
    }
}

internal static class TransferLeakSeed
{
    public static async Task<Guid> TransferAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, warehouse, product) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var other = Bmp.Domain.Core.Warehouse.Create(branch, $"WH-{Guid.NewGuid().ToString("N")[..8]}", "Leak 2", null);
        db.Add(other);
        var unit = await db.Set<Bmp.Domain.Core.ProductUnit>().Where(u => u.ProductId == product).Select(u => u.UnitId).SingleAsync();
        var transfer = Bmp.Domain.Inventory.StockTransfer.Create(
            $"TRF-{Guid.NewGuid().ToString("N")[..8]}", branch, warehouse, other.Id, new DateOnly(2026, 10, 6), null,
            [new Bmp.Domain.Inventory.TransferLineInput(product, unit, 1m, 1m, null, null)]).Value;
        db.Add(transfer);
        await db.SaveChangesAsync();
        return transfer.Id;
    }
}

public sealed class StockTransferLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockTransfer>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => TransferLeakSeed.TransferAsync(Fixture, tenant);
}

public sealed class StockTransferItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockTransferItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var transfer = await TransferLeakSeed.TransferAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Inventory.StockTransferItem>().Where(i => i.TransferId == transfer).Select(i => i.Id).SingleAsync();
    }
}

internal static class CountLeakSeed
{
    public static async Task<Guid> CountAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, warehouse, product) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var count = Bmp.Domain.Inventory.StockCount.Create($"CNT-{Guid.NewGuid().ToString("N")[..8]}", branch, warehouse, Bmp.Domain.Core.StockCountMode.Recompute);
        db.Add(count);
        count.Start([new Bmp.Domain.Inventory.CountSnapshotLine(product, null, Bmp.Domain.Common.Quantity.Of(1m))], DateTime.UtcNow);
        await db.SaveChangesAsync();
        return count.Id;
    }
}

public sealed class StockCountLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockCount>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => CountLeakSeed.CountAsync(Fixture, tenant);
}

public sealed class StockCountItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockCountItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var count = await CountLeakSeed.CountAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Inventory.StockCountItem>().Where(i => i.CountId == count).Select(i => i.Id).SingleAsync();
    }
}

public sealed class StockReservationLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Inventory.StockReservation>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (_, warehouse, product) = await StockLeakSeed.ParentsAsync(Fixture, tenant);
        var id = Guid.NewGuid();
        await using var db = Fixture.Create(tenant).Db;
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [inventory].[StockReservation] ([Id],[ActivityId],[SalesOrderItemId],[WarehouseId],[LocationId],[ProductId],[Quantity],[Status],[CreatedAtUtc],[CreatedBy]) " +
            "VALUES ({0},{1},{2},{3},NULL,{4},1,'Active',SYSUTCDATETIME(),{5})", id, tenant, Guid.NewGuid(), warehouse, product, Guid.NewGuid());
        return id;
    }
}

internal static class PurchaseOrderLeakSeed
{
    public static async Task<Guid> OrderAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, _, product) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var supplier = Bmp.Domain.Core.Supplier.Create(
            $"LK-{Guid.NewGuid().ToString("N")[..8]}", new Bmp.Domain.Core.PartyDetails("Leak", null, null, null, null, null, null, null), null, null);
        db.Add(supplier);
        var unit = await db.Set<Bmp.Domain.Core.ProductUnit>().Where(u => u.ProductId == product).Select(u => u.UnitId).SingleAsync();
        var order = Bmp.Domain.Purchasing.PurchaseOrder.Create(
            $"PO-{Guid.NewGuid().ToString("N")[..8]}", branch, supplier.Id, null, new DateOnly(2026, 10, 6), null, null,
            [new Bmp.Domain.Purchasing.PurchaseOrderLineInput(product, unit, 1m, 1m, 1m)]).Value;
        db.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }
}

public sealed class PurchaseOrderLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Purchasing.PurchaseOrder>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => PurchaseOrderLeakSeed.OrderAsync(Fixture, tenant);
}

public sealed class PurchaseOrderItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Purchasing.PurchaseOrderItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var order = await PurchaseOrderLeakSeed.OrderAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Purchasing.PurchaseOrderItem>().Where(i => i.OrderId == order).Select(i => i.Id).SingleAsync();
    }
}

internal static class PurchaseInvoiceLeakSeed
{
    public static async Task<Guid> InvoiceAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, _, product) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var supplier = Bmp.Domain.Core.Supplier.Create(
            $"LK-{Guid.NewGuid().ToString("N")[..8]}", new Bmp.Domain.Core.PartyDetails("Leak", null, null, null, null, null, null, null), null, null);
        db.Add(supplier);
        var unit = await db.Set<Bmp.Domain.Core.ProductUnit>().Where(u => u.ProductId == product).Select(u => u.UnitId).SingleAsync();
        var day = new DateOnly(2026, 10, 6);
        var invoice = Bmp.Domain.Purchasing.PurchaseInvoice.Create(
            branch, supplier.Id, $"SI-{Guid.NewGuid().ToString("N")[..8]}", day, day, day.AddDays(30), null, null, null,
            [new Bmp.Domain.Purchasing.PurchaseInvoiceLineInput(product, null, unit, 1m, 1m, 1m, 0m, null, null, null)]).Value;
        db.Add(invoice);
        await db.SaveChangesAsync();
        return invoice.Id;
    }
}

public sealed class PurchaseInvoiceLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Purchasing.PurchaseInvoice>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => PurchaseInvoiceLeakSeed.InvoiceAsync(Fixture, tenant);
}

public sealed class PurchaseInvoiceItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Purchasing.PurchaseInvoiceItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var invoice = await PurchaseInvoiceLeakSeed.InvoiceAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Purchasing.PurchaseInvoiceItem>().Where(i => i.PurchaseInvoiceId == invoice).Select(i => i.Id).SingleAsync();
    }
}

internal static class PurchaseReturnLeakSeed
{
    public static async Task<Guid> ReturnAsync(DbFixture fixture, Guid tenant)
    {
        var invoiceId = await PurchaseInvoiceLeakSeed.InvoiceAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var invoice = await db.Set<Bmp.Domain.Purchasing.PurchaseInvoice>().Include(i => i.Items).SingleAsync(i => i.Id == invoiceId);
        var item = invoice.Items.Single();
        var ret = Bmp.Domain.Purchasing.PurchaseReturn.Create(
            $"PR-{Guid.NewGuid().ToString("N")[..8]}", invoice.BranchId, invoice.Id, invoice.SupplierId, null, new DateOnly(2026, 10, 6), null,
            [new Bmp.Domain.Purchasing.PurchaseReturnLineInput(item.Id, item.ProductId, "Leak", 1m, 1m, null)]).Value;
        db.Add(ret);
        await db.SaveChangesAsync();
        return ret.Id;
    }
}

public sealed class PurchaseReturnLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Purchasing.PurchaseReturn>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => PurchaseReturnLeakSeed.ReturnAsync(Fixture, tenant);
}

public sealed class PurchaseReturnItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Purchasing.PurchaseReturnItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var ret = await PurchaseReturnLeakSeed.ReturnAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Purchasing.PurchaseReturnItem>().Where(i => i.ReturnId == ret).Select(i => i.Id).SingleAsync();
    }
}

internal static class SalesInvoiceLeakSeed
{
    public static async Task<Guid> InvoiceAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, _, product) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var customer = Bmp.Domain.Core.Customer.Create(
            $"LK-{Guid.NewGuid().ToString("N")[..8]}", Bmp.Domain.Core.CustomerType.Individual,
            new Bmp.Domain.Core.PartyDetails("Leak", null, null, null, null, null, null, null), null, null);
        db.Add(customer);
        var unit = await db.Set<Bmp.Domain.Core.ProductUnit>().Where(u => u.ProductId == product).Select(u => u.UnitId).SingleAsync();
        var day = new DateOnly(2026, 10, 7);
        var invoice = Bmp.Domain.Sales.SalesInvoice.Create(
            branch, customer.Id, day, day.AddDays(30), null, null,
            [new Bmp.Domain.Sales.SalesInvoiceLineInput(product, null, unit, 1m, 1m, 1m, 0m, null, null)]).Value;
        db.Add(invoice);
        await db.SaveChangesAsync();
        return invoice.Id;
    }
}

public sealed class SalesInvoiceLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Sales.SalesInvoice>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SalesInvoiceLeakSeed.InvoiceAsync(Fixture, tenant);
}

public sealed class SalesInvoiceItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Sales.SalesInvoiceItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var invoice = await SalesInvoiceLeakSeed.InvoiceAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Sales.SalesInvoiceItem>().Where(i => i.SalesInvoiceId == invoice).Select(i => i.Id).SingleAsync();
    }
}

internal static class SalesReturnLeakSeed
{
    public static async Task<Guid> ReturnAsync(DbFixture fixture, Guid tenant)
    {
        var invoiceId = await SalesInvoiceLeakSeed.InvoiceAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var invoice = await db.Set<Bmp.Domain.Sales.SalesInvoice>().Include(i => i.Items).SingleAsync(i => i.Id == invoiceId);
        var item = invoice.Items.Single();
        var ret = Bmp.Domain.Sales.SalesReturn.Create(
            $"SR-{Guid.NewGuid().ToString("N")[..8]}", invoice.BranchId, invoice.Id, invoice.CustomerId, null, new DateOnly(2026, 10, 7), null,
            [new Bmp.Domain.Sales.SalesReturnLineInput(item.Id, item.ProductId, "Leak", 1m, 1m, true, null)]).Value;
        db.Add(ret);
        await db.SaveChangesAsync();
        return ret.Id;
    }
}

public sealed class SalesReturnLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Sales.SalesReturn>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SalesReturnLeakSeed.ReturnAsync(Fixture, tenant);
}

public sealed class SalesReturnItemLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Sales.SalesReturnItem>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var ret = await SalesReturnLeakSeed.ReturnAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        return await db.Set<Bmp.Domain.Sales.SalesReturnItem>().Where(i => i.ReturnId == ret).Select(i => i.Id).SingleAsync();
    }
}

internal static class CreditNoteLeakSeed
{
    public static async Task<(Guid Note, Guid Customer)> NoteAsync(DbFixture fixture, Guid tenant)
    {
        var returnId = await SalesReturnLeakSeed.ReturnAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var ret = await db.Set<Bmp.Domain.Sales.SalesReturn>().SingleAsync(r => r.Id == returnId);
        var number = Random.Shared.NextInt64(1, 1_000_000_000);
        var note = Bmp.Domain.Sales.CreditNote.ForReturn(
            number, $"CN-{number}", ret.BranchId, ret.CustomerId, ret.SalesInvoiceId, ret.Id, new DateOnly(2026, 10, 7), null,
            Bmp.Domain.Common.Money.Of(1m), Bmp.Domain.Common.Money.Zero, Bmp.Domain.Common.Money.Of(1m), Bmp.Domain.Common.Money.Zero, Guid.NewGuid(), DateTime.UtcNow);
        db.Add(note);
        await db.SaveChangesAsync();
        return (note.Id, ret.CustomerId);
    }
}

public sealed class CreditNoteLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Sales.CreditNote>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant) => (await CreditNoteLeakSeed.NoteAsync(Fixture, tenant)).Note;
}

public sealed class CustomerCreditEntryLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Sales.CustomerCreditEntry>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (note, customer) = await CreditNoteLeakSeed.NoteAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        var entry = Bmp.Domain.Sales.CustomerCreditEntry.Earned(customer, Bmp.Domain.Common.Money.Of(1m), note, new DateOnly(2026, 10, 7));
        db.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }
}

internal static class PaymentLeakSeed
{
    public static async Task<Guid> AccountAsync(DbFixture fixture, Guid tenant)
    {
        await using var db = fixture.Create(tenant).Db;
        var account = Bmp.Domain.Finance.FinancialAccount.Create(
            Bmp.Domain.Finance.FinancialAccountType.Cash, null, $"LK{Guid.NewGuid().ToString("N")[..8]}", "Leak", null, null, null, null, Bmp.Domain.Common.Money.Zero).Value;
        db.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    public static async Task<(Guid Payment, Guid Account, Guid Invoice)> PaymentAsync(DbFixture fixture, Guid tenant)
    {
        var invoiceId = await SalesInvoiceLeakSeed.InvoiceAsync(fixture, tenant);
        var accountId = await AccountAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var invoice = await db.Set<Bmp.Domain.Sales.SalesInvoice>().SingleAsync(i => i.Id == invoiceId);
        var number = Random.Shared.NextInt64(1, 1_000_000_000);
        var day = new DateOnly(2026, 10, 7);
        var payment = Bmp.Domain.Finance.Payment.Create(
            Bmp.Domain.Finance.PaymentType.Receipt, Bmp.Domain.Finance.PaymentMethodKind.Cash, Bmp.Domain.Finance.PaymentPartyType.Customer, invoice.CustomerId, invoice.BranchId,
            accountId, Bmp.Domain.Common.Money.Of(10m), day, day, null, null, null, null, number, $"PAY-{number}").Value;
        db.Add(payment);
        await db.SaveChangesAsync();
        return (payment.Id, accountId, invoiceId);
    }
}

public sealed class FinancialAccountLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.FinancialAccount>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => PaymentLeakSeed.AccountAsync(Fixture, tenant);
}

public sealed class PaymentLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.Payment>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant) => (await PaymentLeakSeed.PaymentAsync(Fixture, tenant)).Payment;
}

public sealed class PaymentAllocationLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.PaymentAllocation>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (paymentId, _, invoice) = await PaymentLeakSeed.PaymentAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        var payment = await db.Set<Bmp.Domain.Finance.Payment>().SingleAsync(p => p.Id == paymentId);
        var allocation = payment.Allocate(Bmp.Domain.Finance.AllocationTarget.SalesInvoice, invoice, Bmp.Domain.Common.Money.Of(1m), DateTime.UtcNow).Value;
        db.Add(allocation);
        await db.SaveChangesAsync();
        return allocation.Id;
    }
}

public sealed class AccountTransactionLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.AccountTransaction>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var (paymentId, accountId, _) = await PaymentLeakSeed.PaymentAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        var account = await db.Set<Bmp.Domain.Finance.FinancialAccount>().SingleAsync(a => a.Id == accountId);
        var line = account.Post(Bmp.Domain.Finance.AccountDirection.In, Bmp.Domain.Common.Money.Of(10m), Bmp.Domain.Finance.AccountSourceType.Payment, paymentId, new DateOnly(2026, 10, 7));
        db.Add(line);
        await db.SaveChangesAsync();
        return line.Id;
    }
}

internal static class CashDocumentLeakSeed
{
    public static async Task<Guid> ExpenseAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, account, category) = await ParentsAsync(fixture, tenant, expense: true);
        await using var db = fixture.Create(tenant).Db;
        var day = new DateOnly(2026, 10, 7);
        var expense = Bmp.Domain.Finance.Expense.Create(
            branch, category, null, account, day, day, "Leak", new Bmp.Domain.Finance.CashDocumentTax(null, null, null, Bmp.Domain.Common.Money.Of(1m), Bmp.Domain.Common.Money.Zero)).Value;
        db.Add(expense);
        await db.SaveChangesAsync();
        return expense.Id;
    }

    public static async Task<Guid> IncomeAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, account, category) = await ParentsAsync(fixture, tenant, expense: false);
        await using var db = fixture.Create(tenant).Db;
        var day = new DateOnly(2026, 10, 7);
        var income = Bmp.Domain.Finance.Income.Create(
            branch, category, null, account, day, day, "Leak", new Bmp.Domain.Finance.CashDocumentTax(null, null, null, Bmp.Domain.Common.Money.Of(1m), Bmp.Domain.Common.Money.Zero)).Value;
        db.Add(income);
        await db.SaveChangesAsync();
        return income.Id;
    }

    private static async Task<(Guid Branch, Guid Account, Guid Category)> ParentsAsync(DbFixture fixture, Guid tenant, bool expense)
    {
        var (branch, _, _) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        var account = await PaymentLeakSeed.AccountAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var code = $"LK{Guid.NewGuid().ToString("N")[..8]}";
        Guid category;
        if (expense)
        {
            var c = Bmp.Domain.Finance.ExpenseCategory.Create(code, "Leak", null).Value;
            db.Add(c);
            category = c.Id;
        }
        else
        {
            var c = Bmp.Domain.Finance.IncomeCategory.Create(code, "Leak", null).Value;
            db.Add(c);
            category = c.Id;
        }

        await db.SaveChangesAsync();
        return (branch, account, category);
    }

    public static async Task<Guid> CategoryAsync(DbFixture fixture, Guid tenant, bool expense)
    {
        await using var db = fixture.Create(tenant).Db;
        var code = $"LK{Guid.NewGuid().ToString("N")[..8]}";
        Guid id;
        if (expense)
        {
            var c = Bmp.Domain.Finance.ExpenseCategory.Create(code, "Leak", null).Value;
            db.Add(c);
            id = c.Id;
        }
        else
        {
            var c = Bmp.Domain.Finance.IncomeCategory.Create(code, "Leak", null).Value;
            db.Add(c);
            id = c.Id;
        }

        await db.SaveChangesAsync();
        return id;
    }
}

public sealed class ExpenseCategoryLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.ExpenseCategory>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => CashDocumentLeakSeed.CategoryAsync(Fixture, tenant, expense: true);
}

public sealed class IncomeCategoryLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.IncomeCategory>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => CashDocumentLeakSeed.CategoryAsync(Fixture, tenant, expense: false);
}

public sealed class ExpenseLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.Expense>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => CashDocumentLeakSeed.ExpenseAsync(Fixture, tenant);
}

public sealed class IncomeLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.Income>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => CashDocumentLeakSeed.IncomeAsync(Fixture, tenant);
}

internal static class OnlinePaymentLeakSeed
{
    public static async Task<Guid> GatewayAsync(DbFixture fixture, Guid tenant)
    {
        var account = await PaymentLeakSeed.AccountAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var gateway = Bmp.Domain.Finance.ActivityPaymentGateway.Create(
            Bmp.Domain.Finance.PaymentGateway.ThawaniId, Bmp.Domain.Finance.GatewayMode.Test, "pk", "protected-secret", "protected-webhook", account, true).Value;
        db.Add(gateway);
        await db.SaveChangesAsync();
        return gateway.Id;
    }

    public static async Task<Guid> TransactionAsync(DbFixture fixture, Guid tenant)
    {
        var gatewayId = await GatewayAsync(fixture, tenant);
        var invoice = await SalesInvoiceLeakSeed.InvoiceAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var transaction = Bmp.Domain.Finance.OnlinePaymentTransaction.Initiate(
            gatewayId, Bmp.Domain.Finance.PaymentGateway.ThawaniId, invoice, Bmp.Domain.Common.Money.Of(1m), "OMR", "BMP-" + Guid.NewGuid().ToString("N"), DateTime.UtcNow.AddHours(24));
        db.Add(transaction);
        await db.SaveChangesAsync();
        return transaction.Id;
    }
}

public sealed class ActivityPaymentGatewayLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.ActivityPaymentGateway>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => OnlinePaymentLeakSeed.GatewayAsync(Fixture, tenant);
}

public sealed class OnlinePaymentTransactionLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.OnlinePaymentTransaction>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => OnlinePaymentLeakSeed.TransactionAsync(Fixture, tenant);
}

public sealed class OnlineRefundLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Finance.OnlineRefund>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var transaction = await OnlinePaymentLeakSeed.TransactionAsync(Fixture, tenant);
        await using var db = Fixture.Create(tenant).Db;
        var refund = Bmp.Domain.Finance.OnlineRefund.Request(transaction, Bmp.Domain.Common.Money.Of(1m), "Leak");
        db.Add(refund);
        await db.SaveChangesAsync();
        return refund.Id;
    }
}

internal static class HrLeakSeed
{
    public static Bmp.Domain.Hr.EmployeeDetails Details() => new(
        "Leak Employee", null, Bmp.Domain.Hr.EmployeeGender.Male, null, "OM", null, null, null, null, null, null, null, null, null, null, null,
        new DateOnly(2025, 1, 1), null, Bmp.Domain.Hr.EmploymentType.FullTime, null, null, null, null, true, null);

    private static string Code() => $"LK{Guid.NewGuid().ToString("N")[..8]}";

    public static async Task<Guid> EmployeeAsync(DbFixture fixture, Guid tenant)
    {
        await using var db = fixture.Create(tenant).Db;
        var employee = Bmp.Domain.Hr.Employee.Create(Code(), Details()).Value;
        employee.SetSalary(Money.Of(500m), Money.Of(100m), Money.Of(50m), Money.Zero);
        db.Add(employee);
        await db.SaveChangesAsync();
        return employee.Id;
    }

    public static async Task<Guid> LeaveTypeAsync(DbFixture fixture, Guid tenant)
    {
        await using var db = fixture.Create(tenant).Db;
        var type = Bmp.Domain.Hr.LeaveType.Create(Code(), "Leak", null, Bmp.Domain.Hr.LeaveKind.Annual, 30m, true, false, 0m).Value;
        db.Add(type);
        await db.SaveChangesAsync();
        return type.Id;
    }
}

public sealed class DepartmentLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.Department>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var row = Bmp.Domain.Hr.Department.Create($"LK{Guid.NewGuid().ToString("N")[..8]}", "Leak", null).Value;
        db.Add(row);
        return Task.FromResult(row.Id);
    });
}

public sealed class JobPositionLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.JobPosition>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var row = Bmp.Domain.Hr.JobPosition.Create($"LK{Guid.NewGuid().ToString("N")[..8]}", "Leak", null).Value;
        db.Add(row);
        return Task.FromResult(row.Id);
    });
}

public sealed class EmployeeLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.Employee>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => HrLeakSeed.EmployeeAsync(Fixture, tenant);
}

public sealed class EmployeeDocumentLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.EmployeeDocument>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var employee = await HrLeakSeed.EmployeeAsync(Fixture, tenant);
        return await SaveAsync(tenant, db =>
        {
            var row = Bmp.Domain.Hr.EmployeeDocument.Create(employee, Bmp.Domain.Hr.HrDocumentType.Passport, "P1", null, null, null).Value;
            db.Add(row);
            return Task.FromResult(row.Id);
        });
    }
}

public sealed class HrSettingsLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.HrSettings>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var row = Bmp.Domain.Hr.HrSettings.Oman();
        db.Add(row);
        return Task.FromResult(row.Id);
    });
}

public sealed class LeaveTypeLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.LeaveType>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => HrLeakSeed.LeaveTypeAsync(Fixture, tenant);
}

public sealed class LeaveBalanceLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.LeaveBalance>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var employee = await HrLeakSeed.EmployeeAsync(Fixture, tenant);
        var type = await HrLeakSeed.LeaveTypeAsync(Fixture, tenant);
        return await SaveAsync(tenant, db =>
        {
            var row = Bmp.Domain.Hr.LeaveBalance.Open(employee, type, 2026, 30m, 0m);
            db.Add(row);
            return Task.FromResult(row.Id);
        });
    }
}

public sealed class LeaveRequestLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.LeaveRequest>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var employee = await HrLeakSeed.EmployeeAsync(Fixture, tenant);
        var type = await HrLeakSeed.LeaveTypeAsync(Fixture, tenant);
        return await SaveAsync(tenant, db =>
        {
            var row = Bmp.Domain.Hr.LeaveRequest.Create(employee, type, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2), 2m, null).Value;
            db.Add(row);
            return Task.FromResult(row.Id);
        });
    }
}

public sealed class PublicHolidayLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.PublicHoliday>(fixture)
{
    protected override Task<Guid> SeedAsync(Guid tenant) => SaveAsync(tenant, db =>
    {
        var row = Bmp.Domain.Hr.PublicHoliday.Create(new DateOnly(2026, 11, 18), "Leak", null).Value;
        db.Add(row);
        return Task.FromResult(row.Id);
    });
}

public sealed class AttendanceRecordLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.AttendanceRecord>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var employee = await HrLeakSeed.EmployeeAsync(Fixture, tenant);
        return await SaveAsync(tenant, db =>
        {
            var row = Bmp.Domain.Hr.AttendanceRecord.Create(employee, new DateOnly(2026, 3, 1), Bmp.Domain.Hr.AttendanceStatus.Present, new TimeOnly(8, 0), new TimeOnly(16, 0), null, Bmp.Domain.Hr.HrSettings.Oman()).Value;
            db.Add(row);
            return Task.FromResult(row.Id);
        });
    }
}

public sealed class EmployeeLoanLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.EmployeeLoan>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var employee = await HrLeakSeed.EmployeeAsync(Fixture, tenant);
        return await SaveAsync(tenant, db =>
        {
            var row = Bmp.Domain.Hr.EmployeeLoan.Create(employee, Money.Of(100m), Money.Of(50m), 2026, 3, null).Value;
            db.Add(row);
            return Task.FromResult(row.Id);
        });
    }
}

public sealed class PayrollAdjustmentLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.PayrollAdjustment>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant)
    {
        var employee = await HrLeakSeed.EmployeeAsync(Fixture, tenant);
        return await SaveAsync(tenant, db =>
        {
            var row = Bmp.Domain.Hr.PayrollAdjustment.Create(employee, 2026, 3, Bmp.Domain.Hr.PayrollAdjustmentKind.Addition, Money.Of(10m), "Leak").Value;
            db.Add(row);
            return Task.FromResult(row.Id);
        });
    }
}

internal static class PayrollLeakSeed
{
    public static async Task<(Guid Run, Guid Line)> RunAsync(DbFixture fixture, Guid tenant)
    {
        var (branch, _, _) = await StockLeakSeed.ParentsAsync(fixture, tenant);
        var employeeId = await HrLeakSeed.EmployeeAsync(fixture, tenant);
        await using var db = fixture.Create(tenant).Db;
        var employee = await db.Set<Bmp.Domain.Hr.Employee>().SingleAsync(e => e.Id == employeeId);
        var input = new Bmp.Domain.Hr.PayrollInput(
            Money.Of(500m), Money.Of(100m), Money.Of(50m), Money.Zero, true, 30m, 0m, 0m, 0, Money.Zero, Money.Zero, Money.Zero);
        var line = Bmp.Domain.Hr.PayrollLine.From(employee, input, Bmp.Domain.Hr.PayrollCalculator.Calculate(input, Bmp.Domain.Hr.HrSettings.Oman()));
        var run = Bmp.Domain.Hr.PayrollRun.Create(2026, 3, branch).Value;
        run.SetLines([line]).IsSuccess.ShouldBeTrue();
        db.Add(run);
        await db.SaveChangesAsync();
        return (run.Id, line.Id);
    }
}

public sealed class PayrollRunLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.PayrollRun>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant) => (await PayrollLeakSeed.RunAsync(Fixture, tenant)).Run;
}

public sealed class PayrollLineLeakTests(DbFixture fixture) : TenantLeakTests<Bmp.Domain.Hr.PayrollLine>(fixture)
{
    protected override async Task<Guid> SeedAsync(Guid tenant) => (await PayrollLeakSeed.RunAsync(Fixture, tenant)).Line;
}
