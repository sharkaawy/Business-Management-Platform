using Bmp.Application.Authorization;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

/// <summary>ERD §3.2. Seed: Oman first (TAX-1); other GCC states ready for later.</summary>
internal sealed class CountryConfiguration : IEntityTypeConfiguration<Country>
{
    public void Configure(EntityTypeBuilder<Country> builder)
    {
        builder.ToTable("Country", Schemas.Platform);
        builder.HasKey(x => x.Code);
        builder.Property(x => x.Code).HasColumnType("char(2)");
        builder.Property(x => x.NameKey).HasMaxLength(100);
        builder.Property(x => x.DefaultCurrencyCode).HasColumnType("char(3)");
        builder.Property(x => x.DefaultTimeZone).HasMaxLength(64);
        builder.HasOne<Currency>().WithMany().HasForeignKey(x => x.DefaultCurrencyCode);

        builder.HasData(
            new { Code = "OM", NameKey = "Countries.OM", DefaultCurrencyCode = "OMR", DefaultTimeZone = "Asia/Muscat" },
            new { Code = "AE", NameKey = "Countries.AE", DefaultCurrencyCode = "AED", DefaultTimeZone = "Asia/Dubai" },
            new { Code = "SA", NameKey = "Countries.SA", DefaultCurrencyCode = "SAR", DefaultTimeZone = "Asia/Riyadh" },
            new { Code = "KW", NameKey = "Countries.KW", DefaultCurrencyCode = "KWD", DefaultTimeZone = "Asia/Kuwait" },
            new { Code = "BH", NameKey = "Countries.BH", DefaultCurrencyCode = "BHD", DefaultTimeZone = "Asia/Bahrain" },
            new { Code = "QA", NameKey = "Countries.QA", DefaultCurrencyCode = "QAR", DefaultTimeZone = "Asia/Qatar" });
    }
}

internal sealed class CurrencyConfiguration : IEntityTypeConfiguration<Currency>
{
    public void Configure(EntityTypeBuilder<Currency> builder)
    {
        builder.ToTable("Currency", Schemas.Platform);
        builder.HasKey(x => x.Code);
        builder.Property(x => x.Code).HasColumnType("char(3)");
        builder.Property(x => x.Symbol).HasMaxLength(10);
        builder.ToTable(t => t.HasCheckConstraint("CK_Currency_DecimalPlaces", "[DecimalPlaces] BETWEEN 0 AND 3"));

        builder.HasData(
            new { Code = "OMR", DecimalPlaces = (byte)3, Symbol = "ر.ع." },
            new { Code = "AED", DecimalPlaces = (byte)2, Symbol = "د.إ" },
            new { Code = "SAR", DecimalPlaces = (byte)2, Symbol = "ر.س" },
            new { Code = "KWD", DecimalPlaces = (byte)3, Symbol = "د.ك" },
            new { Code = "BHD", DecimalPlaces = (byte)3, Symbol = "د.ب" },
            new { Code = "QAR", DecimalPlaces = (byte)2, Symbol = "ر.ق" });
    }
}

internal sealed class ModuleConfiguration : IEntityTypeConfiguration<Module>
{
    public void Configure(EntityTypeBuilder<Module> builder)
    {
        builder.ToTable("Module", Schemas.Platform);
        builder.HasKey(x => x.Code);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.NameKey).HasMaxLength(100);

        builder.HasData(ModuleCodes.All.Select(m => new { m.Code, m.NameKey, m.IsCore, m.SortOrder }));
    }
}

internal sealed class ModuleDependencyConfiguration : IEntityTypeConfiguration<ModuleDependency>
{
    public void Configure(EntityTypeBuilder<ModuleDependency> builder)
    {
        builder.ToTable("ModuleDependency", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_ModuleDependency_NotSelf", "[ModuleCode] <> [DependsOnModuleCode]"));
        builder.HasKey(x => new { x.ModuleCode, x.DependsOnModuleCode });
        builder.Property(x => x.ModuleCode).HasMaxLength(30);
        builder.Property(x => x.DependsOnModuleCode).HasMaxLength(30);
        builder.HasOne<Module>().WithMany().HasForeignKey(x => x.ModuleCode);
        builder.HasOne<Module>().WithMany().HasForeignKey(x => x.DependsOnModuleCode);

        builder.HasData(ModuleCodes.All.SelectMany(m => m.DependsOn.Select(d => new { ModuleCode = m.Code, DependsOnModuleCode = d })));
    }
}

internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permission", Schemas.Platform);
        builder.HasKey(x => x.Code);
        builder.Property(x => x.Code).HasMaxLength(100);
        builder.Property(x => x.ModuleCode).HasMaxLength(30);
        builder.Property(x => x.NameKey).HasMaxLength(120);
        builder.HasOne<Module>().WithMany().HasForeignKey(x => x.ModuleCode);

        builder.HasData(Permissions.All.Select(p => new { p.Code, p.ModuleCode, p.NameKey, p.IsSensitive }));
    }
}

internal sealed class ActivityConfiguration : IEntityTypeConfiguration<Activity>
{
    public void Configure(EntityTypeBuilder<Activity> builder)
    {
        builder.ToTable("Activity", Schemas.Platform, t =>
            t.HasCheckConstraint(
                "CK_Activity_StatusReason",
                "[Status] NOT IN ('Rejected','Suspended','Cancelled') OR [StatusReason] IS NOT NULL"));

        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.RegistrationNumber).HasMaxLength(50);
        builder.Property(x => x.TaxNumber).HasMaxLength(50);
        builder.Property(x => x.CountryCode).HasColumnType("char(2)");
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)");
        builder.Property(x => x.TimeZone).HasMaxLength(64);
        builder.Property(x => x.DefaultCulture).HasMaxLength(10);
        builder.Property(x => x.StatusReason).HasMaxLength(500);

        builder.HasIndex(x => x.RegistrationNumber).IsUnique(); // ACT-11
        builder.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryCode);
        builder.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyCode);
    }
}

internal sealed class ActivityModuleConfiguration : IEntityTypeConfiguration<ActivityModule>
{
    public void Configure(EntityTypeBuilder<ActivityModule> builder)
    {
        builder.ToTable("ActivityModule", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_ActivityModule_OverrideReason", "[Source] <> 'AdminOverride' OR [Reason] IS NOT NULL"));
        builder.Property(x => x.ModuleCode).HasMaxLength(30);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.HasIndex(x => new { x.ActivityId, x.ModuleCode }).IsUnique();
        builder.HasOne<Module>().WithMany().HasForeignKey(x => x.ModuleCode);
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Role", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_Role_MaxDiscount", "[MaxDiscountPercent] IS NULL OR [MaxDiscountPercent] BETWEEN 0 AND 100"));
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.SystemRoleKey).HasMaxLength(30);
        builder.Property(x => x.MaxDiscountPercent).HasPrecision(5, 2);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.SystemRoleKey }).IsUnique().HasFilter("[SystemRoleKey] IS NOT NULL");

        builder.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("RolePermission", Schemas.Platform);
        builder.Property(x => x.PermissionCode).HasMaxLength(100);
        builder.HasIndex(x => new { x.ActivityId, x.RoleId, x.PermissionCode }).IsUnique();
        builder.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode);
    }
}

internal sealed class ActivityMembershipConfiguration : IEntityTypeConfiguration<ActivityMembership>
{
    public void Configure(EntityTypeBuilder<ActivityMembership> builder)
    {
        builder.ToTable("ActivityMembership", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_ActivityMembership_PrimaryIsOwner", "[IsPrimaryOwner] = 0 OR [IsOwner] = 1"));

        builder.HasIndex(x => new { x.ActivityId, x.UserId }).IsUnique();
        builder.HasIndex(x => x.ActivityId).IsUnique().HasFilter("[IsPrimaryOwner] = 1"); // USR-2
        builder.HasIndex(x => x.UserId); // "my Activities" on sign-in

        builder.HasOne<Identity.AppUser>().WithMany().HasForeignKey(x => x.UserId);
        builder.HasMany(x => x.Roles).WithOne().HasForeignKey(x => x.MembershipId);
        builder.Navigation(x => x.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.ActiveRoleIds);
        builder.Ignore(x => x.IsActive);
    }
}

internal sealed class ActivityMembershipRoleConfiguration : IEntityTypeConfiguration<ActivityMembershipRole>
{
    public void Configure(EntityTypeBuilder<ActivityMembershipRole> builder)
    {
        builder.ToTable("ActivityMembershipRole", Schemas.Platform);
        builder.HasIndex(x => new { x.ActivityId, x.MembershipId, x.RoleId }).IsUnique().HasFilter("[RemovedAtUtc] IS NULL");
        builder.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
        builder.Ignore(x => x.IsActive);
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("Invitation", Schemas.Platform);
        builder.Property(x => x.Email).HasMaxLength(256);
        builder.Property(x => x.TokenHash).HasColumnType("binary(32)");
        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.Email }).IsUnique().HasFilter("[Status] = 'Pending'");
        builder.HasMany(x => x.Roles).WithOne().HasForeignKey(x => x.InvitationId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class InvitationRoleConfiguration : IEntityTypeConfiguration<InvitationRole>
{
    public void Configure(EntityTypeBuilder<InvitationRole> builder)
    {
        builder.ToTable("InvitationRole", Schemas.Platform);
        builder.HasIndex(x => new { x.ActivityId, x.InvitationId, x.RoleId }).IsUnique();
        builder.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
    }
}
