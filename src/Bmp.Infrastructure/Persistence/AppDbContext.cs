using System.Linq.Expressions;
using System.Reflection;
using Bmp.Application.Abstractions;
using Bmp.Domain.Audit;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Persistence.Conventions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Bmp.Infrastructure.Persistence;

/// <summary>
/// The one DbContext (AR-24). Owns three guarantees so no handler can forget them:
/// tenant filtering and stamping (ISO-1, GEN-1, D4), audit fields (GEN-8), and audit entries written in
/// the same SaveChanges as the change (AUD-2).
/// </summary>
internal class AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>, IAppDbContext, IUnitOfWork, Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.IDataProtectionKeyContext
{
    /// <summary>Arabic-aware sorting and search; accent-insensitive so tashkeel and hamza forms match.</summary>
    public const string DatabaseCollation = "Arabic_100_CI_AI";

    /// <summary>AR-30: the shared Data Protection key ring (gateway secrets). Not tenant data.</summary>
    public DbSet<Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    public const string TenantFilter = "Tenant";

    /// <summary>BRN-4: documents of branches the signed-in member cannot use are invisible to every query.</summary>
    public const string BranchFilter = "Branch";

    private static readonly PropertyInfo BranchRestrictedProperty =
        typeof(AppDbContext).GetProperty(nameof(BranchRestricted), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly PropertyInfo AccessibleBranchesProperty =
        typeof(AppDbContext).GetProperty(nameof(AccessibleBranches), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly PropertyInfo CurrentActivityIdProperty =
        typeof(AppDbContext).GetProperty(nameof(CurrentActivityId), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly AuditBuffer _audit;
    private readonly IRequestContext _request;

    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenant,
        ICurrentUser user,
        IClock clock,
        AuditBuffer audit,
        IRequestContext request)
        : this((DbContextOptions)options, tenant, user, clock, audit, request)
    {
    }

    protected AppDbContext(
        DbContextOptions options,
        ITenantContext tenant,
        ICurrentUser user,
        IClock clock,
        AuditBuffer audit,
        IRequestContext request)
        : base(options)
    {
        _tenant = tenant;
        _user = user;
        _clock = clock;
        _audit = audit;
        _request = request;
    }

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>Read by the tenant query filter when a query runs; throws without a tenant (fail closed, AR-22).</summary>
    private Guid CurrentActivityId => _tenant.ActivityId;

    /// <summary>Read by the branch query filter; false for jobs, Platform Admin operations, Owners and scope All.</summary>
    private bool BranchRestricted => _tenant.AccessibleBranchIds is not null;

    private Guid[] AccessibleBranches => _tenant.AccessibleBranchIds?.ToArray() ?? [];

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (WritesTenantData())
        {
            var activityId = _tenant.ActivityId;
            EnsureWritable(Set<Activity>().AsNoTracking()
                .Where(a => a.Id == activityId)
                .Select(a => (ActivityStatus?)a.Status)
                .FirstOrDefault());
        }

        var prepared = PrepareSave();
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch
        {
            UndoPrepare(prepared);
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (WritesTenantData())
        {
            var activityId = _tenant.ActivityId; // throws without a tenant context, before any query is built
            var status = await Set<Activity>().AsNoTracking()
                .Where(a => a.Id == activityId)
                .Select(a => (ActivityStatus?)a.Status)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            EnsureWritable(status);
        }

        var prepared = PrepareSave();
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            UndoPrepare(prepared);
            throw;
        }
    }

    public void DiscardChanges() => ChangeTracker.Clear();

    /// <summary>
    /// ACT-6, the single enforcement point: tenant data is written only while the Activity is writable. Platform
    /// operations and jobs are exempt (they renew, reactivate and bootstrap Activities). Reads are never blocked.
    /// </summary>
    private bool WritesTenantData() =>
        !_tenant.IsPlatformOperation
        && ChangeTracker.Entries().Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is TenantEntity);

    private static void EnsureWritable(ActivityStatus? status)
    {
        if (status is { } s && !Activity.AllowsWrites(s))
        {
            throw new ActivityReadOnlyException();
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // D7, CN-001, AR-24
        configurationBuilder.Properties<decimal>().HavePrecision(18, 3);
        configurationBuilder.Properties<Money>().HaveConversion<MoneyConverter>().HavePrecision(18, 3);
        configurationBuilder.Properties<Cost>().HaveConversion<CostConverter>().HavePrecision(18, 6);
        configurationBuilder.Properties<Quantity>().HaveConversion<QuantityConverter>().HavePrecision(18, 3);

        // D8, GEN-3
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>().HaveColumnType("datetime2(3)");

        configurationBuilder.Properties<string>().HaveMaxLength(256);
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.UseCollation(DatabaseCollation);
        ConfigureIdentity(modelBuilder);
        modelBuilder.Entity<Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey>(key =>
        {
            key.ToTable("DataProtectionKeys", Schemas.Ops);
            key.Property(x => x.FriendlyName).HasMaxLength(200);
            key.Property(x => x.Xml).HasColumnType("nvarchar(max)"); // the key XML is longer than the 256 default
        });
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        ApplyEntityConventions(modelBuilder);
    }

    private void ApplyEntityConventions(ModelBuilder modelBuilder)
    {
        foreach (var clrType in modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType).ToList())
        {
            if (!typeof(Entity).IsAssignableFrom(clrType))
            {
                continue;
            }

            var entity = modelBuilder.Entity(clrType);
            entity.Property(nameof(Entity.Id)).ValueGeneratedOnAdd();

            if (typeof(IHasRowVersion).IsAssignableFrom(clrType))
            {
                entity.Property(nameof(IHasRowVersion.RowVersion)).IsRowVersion();
            }

            if (typeof(TenantEntity).IsAssignableFrom(clrType))
            {
                // E-1: tenant rows clustered together; (ActivityId, Id) is the target of composite FKs (E-2).
                entity.HasKey(nameof(Entity.Id)).IsClustered(false);
                entity.HasAlternateKey(nameof(TenantEntity.ActivityId), nameof(Entity.Id)).IsClustered();
                entity.HasQueryFilter(TenantFilter, TenantFilterFor(clrType));

                if (typeof(IBranchScoped).IsAssignableFrom(clrType))
                {
                    entity.HasQueryFilter(BranchFilter, BranchFilterFor(clrType));
                }

                if (typeof(IWarehouseScoped).IsAssignableFrom(clrType))
                {
                    var build = typeof(AppDbContext).GetMethod(nameof(WarehouseBranchFilter), BindingFlags.Instance | BindingFlags.NonPublic)!.MakeGenericMethod(clrType);
                    entity.HasQueryFilter(BranchFilter, (LambdaExpression)build.Invoke(this, null)!);
                }

                // No orphan tenant data: every tenant row belongs to an existing Activity.
                entity.HasOne(typeof(Activity)).WithMany().HasForeignKey(nameof(TenantEntity.ActivityId));
            }
        }

        ApplyForeignKeyConventions(modelBuilder.Model);
    }

    /// <summary>
    /// E-2 (GEN-2, R2): every FK between two tenant tables becomes <c>(ActivityId, XId) → (ActivityId, Id)</c>,
    /// so SQL Server itself rejects a cross-tenant reference, even from raw SQL.
    /// E-6: no cascades unless a configuration asked for one explicitly (document → its own lines).
    /// </summary>
    private static void ApplyForeignKeyConventions(IMutableModel model)
    {
        foreach (var fk in model.GetEntityTypes().SelectMany(t => t.GetDeclaredForeignKeys()).ToList())
        {
            if (((IConventionForeignKey)fk).GetDeleteBehaviorConfigurationSource() != ConfigurationSource.Explicit)
            {
                fk.DeleteBehavior = DeleteBehavior.NoAction;
            }

            if (!IsTenant(fk.DeclaringEntityType) || !IsTenant(fk.PrincipalEntityType)
                || fk.Properties.Any(p => p.Name == nameof(TenantEntity.ActivityId)))
            {
                continue;
            }

            if (fk.Properties.Count != 1 || !fk.PrincipalKey.IsPrimaryKey())
            {
                throw new InvalidOperationException(
                    $"FK {fk.DeclaringEntityType.DisplayName()} → {fk.PrincipalEntityType.DisplayName()} must reference the principal's Id to be made tenant-safe (E-2).");
            }

            var principalKey = fk.PrincipalEntityType.FindKey(
            [
                fk.PrincipalEntityType.FindProperty(nameof(TenantEntity.ActivityId))!,
                fk.PrincipalEntityType.FindProperty(nameof(Entity.Id))!,
            ])!;

            fk.SetProperties(
                [fk.DeclaringEntityType.FindProperty(nameof(TenantEntity.ActivityId))!, fk.Properties[0]],
                principalKey);
        }

        static bool IsTenant(IReadOnlyEntityType type) => typeof(TenantEntity).IsAssignableFrom(type.ClrType);
    }

    /// <summary>Identity tables in the identity schema without the AspNet prefix (ERD §1.4).</summary>
    private static void ConfigureIdentity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(b =>
        {
            b.ToTable("User", Schemas.Identity);
            b.Property(x => x.FullName).HasMaxLength(200);
            b.Property(x => x.PreferredCulture).HasMaxLength(10);
        });
        modelBuilder.Entity<IdentityRole<Guid>>().ToTable("Role", Schemas.Identity);
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("UserRole", Schemas.Identity);
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaim", Schemas.Identity);
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogin", Schemas.Identity);
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("UserToken", Schemas.Identity);
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaim", Schemas.Identity);
    }

    /// <summary>BRN-4 for rows that belong to a warehouse: visible when the warehouse's branch is one the member can use.</summary>
    private Expression<Func<T, bool>> WarehouseBranchFilter<T>()
        where T : class, IWarehouseScoped =>
        e => !BranchRestricted || Set<Bmp.Domain.Core.Warehouse>().Any(w => w.Id == e.WarehouseId && AccessibleBranches.Contains(w.BranchId));

    private LambdaExpression BranchFilterFor(Type clrType)
    {
        var e = Expression.Parameter(clrType, "e");
        var self = Expression.Constant(this);
        var contains = Expression.Call(
            typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)],
            Expression.Property(self, AccessibleBranchesProperty),
            Expression.Property(e, nameof(IBranchScoped.BranchId)));
        var body = Expression.OrElse(Expression.Not(Expression.Property(self, BranchRestrictedProperty)), contains);
        return Expression.Lambda(body, e);
    }

    private LambdaExpression TenantFilterFor(Type clrType)
    {
        var e = Expression.Parameter(clrType, "e");
        var body = Expression.Equal(
            Expression.Property(e, nameof(TenantEntity.ActivityId)),
            Expression.Property(Expression.Constant(this), CurrentActivityIdProperty));
        return Expression.Lambda(body, e);
    }

    private PreparedSave PrepareSave()
    {
        var entries = ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (entries.Count == 0 && !_audit.HasPending)
        {
            return PreparedSave.Empty;
        }

        var now = _clock.UtcNow.UtcDateTime;

        foreach (var entry in entries)
        {
            if (entry.Entity is TenantEntity)
            {
                GuardTenant(entry);
            }

            if (entry.Entity is Entity)
            {
                StampAuditFields(entry, now);
            }
        }

        return WriteAuditEntries(entries, now);
    }

    private void GuardTenant(EntityEntry entry)
    {
        var activityId = entry.Property(nameof(TenantEntity.ActivityId));
        var current = _tenant.ActivityId; // throws without a tenant context

        switch (entry.State)
        {
            case EntityState.Added:
                // ActivityId is both a key part and an FK to Activity, so EF gives new rows a temporary value
                // until it is stamped. Only a real, different value is an attempt to write into another tenant.
                var given = (Guid)activityId.CurrentValue!;
                if (!activityId.IsTemporary && given != Guid.Empty && given != current)
                {
                    throw new InvalidOperationException($"Cannot add {entry.Metadata.ClrType.Name} for another Activity (GEN-1).");
                }

                activityId.CurrentValue = current;
                activityId.IsTemporary = false;
                break;

            case EntityState.Modified or EntityState.Deleted:
                // Also catches rows attached by hand with another tenant's Id (a stub delete bypasses the filter).
                if ((Guid)activityId.OriginalValue! != current || activityId.IsModified)
                {
                    throw new InvalidOperationException($"Cannot change {entry.Metadata.ClrType.Name} of another Activity or move it (GEN-1).");
                }

                break;
        }
    }

    private void StampAuditFields(EntityEntry entry, DateTime now)
    {
        switch (entry.State)
        {
            case EntityState.Added:
                entry.Property(nameof(Entity.CreatedAtUtc)).CurrentValue = now;
                entry.Property(nameof(Entity.CreatedBy)).CurrentValue = _user.UserId;
                break;

            case EntityState.Modified:
                if (entry.Property(nameof(Entity.CreatedAtUtc)).IsModified || entry.Property(nameof(Entity.CreatedBy)).IsModified)
                {
                    throw new InvalidOperationException("Creation fields cannot be changed (GEN-8).");
                }

                entry.Property(nameof(Entity.UpdatedAtUtc)).CurrentValue = now;
                entry.Property(nameof(Entity.UpdatedBy)).CurrentValue = _user.UserId;
                break;
        }
    }

    private PreparedSave WriteAuditEntries(List<EntityEntry> entries, DateTime now)
    {
        var pending = _audit.Drain();
        var changes = entries.Where(e => e.Entity is IAudited).Select(EntityChange.From).ToList();

        if (pending.Count == 0 && changes.Count == 0)
        {
            return PreparedSave.Empty;
        }

        Guid? activityId = _tenant.HasTenant ? _tenant.ActivityId : null;
        // Anonymous requests (a failed sign-in) may record a security event, but never attributed data (GEN-8).
        Guid? userId = _user.IsAuthenticated || _user.Actor.StartsWith("system:", StringComparison.Ordinal) ? _user.UserId : null;
        var actor = _user.Actor;

        var added = new List<EntityEntry>();

        foreach (var c in changes)
        {
            added.Add(Add(AuditLog.Create(
                activityId, userId, actor, c.Action, c.EntityType, c.EntityId, c.OldValues, c.NewValues,
                null, _request.IpAddress, _request.UserAgent, _request.CorrelationId, now)));
        }

        foreach (var p in pending)
        {
            added.Add(Add(AuditLog.Create(
                activityId, userId, actor, p.Action, p.EntityType, p.EntityId, p.OldValues, p.NewValues,
                p.Reason, _request.IpAddress, _request.UserAgent, _request.CorrelationId, now)));
        }

        return new PreparedSave(added, pending);
    }

    /// <summary>A failed save must not leave audit rows tracked or lose buffered entries, so a retry is clean.</summary>
    private void UndoPrepare(PreparedSave prepared)
    {
        foreach (var entry in prepared.AuditEntries)
        {
            entry.State = EntityState.Detached;
        }

        _audit.Restore(prepared.Pending);
    }

    private sealed record PreparedSave(IReadOnlyList<EntityEntry> AuditEntries, IReadOnlyList<PendingAudit> Pending)
    {
        public static readonly PreparedSave Empty = new([], []);
    }
}
