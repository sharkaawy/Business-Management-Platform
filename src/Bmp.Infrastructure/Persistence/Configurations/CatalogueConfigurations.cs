using System.Security.Cryptography;
using System.Text;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

/// <summary>Stable ids for seeded rows, so a migration and a test database agree and the seed is idempotent.</summary>
internal static class SeedIds
{
    public static Guid For(string name) => new(MD5.HashData(Encoding.UTF8.GetBytes(name)));

    public static Guid Plan(string code) => For($"plan:{code}");

    public static Guid TaxTemplate(string country, string code) => For($"taxtemplate:{country}:{code}");
}

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("Plan", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_Plan_TrialDays", "[IsTrial] = 0 OR [TrialDays] > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)");
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyCode);

        builder.HasData(PlanCatalog.All.Select(p => new
        {
            Id = SeedIds.Plan(p.Code),
            p.Code,
            p.Name,
            p.IsTrial,
            p.TrialDays,
            p.BillingCycle,
            Price = Money.Of(0m),
            CurrencyCode = "OMR",
            IsPublic = false,
            Status = CatalogStatus.Active,
        }));
    }
}

internal sealed class PlanModuleConfiguration : IEntityTypeConfiguration<PlanModule>
{
    public void Configure(EntityTypeBuilder<PlanModule> builder)
    {
        builder.ToTable("PlanModule", Schemas.Platform);
        builder.HasKey(x => new { x.PlanId, x.ModuleCode });
        builder.Property(x => x.ModuleCode).HasMaxLength(30);
        builder.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId);
        builder.HasOne<Module>().WithMany().HasForeignKey(x => x.ModuleCode);

        builder.HasData(PlanCatalog.All.SelectMany(p => p.Modules.Select(m => new { PlanId = SeedIds.Plan(p.Code), ModuleCode = m })));
    }
}

internal sealed class LimitDefinitionConfiguration : IEntityTypeConfiguration<LimitDefinition>
{
    public void Configure(EntityTypeBuilder<LimitDefinition> builder)
    {
        builder.ToTable("LimitDefinition", Schemas.Platform);
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(30);
        builder.Property(x => x.NameKey).HasMaxLength(100);

        builder.HasData(LimitKeys.All.Select(l => new { l.Key, NameKey = $"Limits.{l.Key}", l.Unit }));
    }
}

internal sealed class PlanLimitConfiguration : IEntityTypeConfiguration<PlanLimit>
{
    public void Configure(EntityTypeBuilder<PlanLimit> builder)
    {
        builder.ToTable("PlanLimit", Schemas.Platform);
        builder.HasKey(x => new { x.PlanId, x.LimitKey });
        builder.Property(x => x.LimitKey).HasMaxLength(30);
        builder.Property(x => x.Value).HasColumnType("bigint");
        builder.Ignore(x => x.IsUnlimited);
        builder.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId);
        builder.HasOne<LimitDefinition>().WithMany().HasForeignKey(x => x.LimitKey);

        builder.HasData(PlanCatalog.All.SelectMany(p =>
            p.Limits.Select(l => new { PlanId = SeedIds.Plan(p.Code), LimitKey = l.Key, Value = (long?)l.Value })));
    }
}

internal sealed class TaxTemplateConfiguration : IEntityTypeConfiguration<TaxTemplate>
{
    public void Configure(EntityTypeBuilder<TaxTemplate> builder)
    {
        builder.ToTable("TaxTemplate", Schemas.Platform);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.CountryCode).HasColumnType("char(2)");
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.NameKey).HasMaxLength(100);
        builder.HasIndex(x => new { x.CountryCode, x.Code }).IsUnique();
        builder.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryCode);

        builder.HasData(TaxCatalog.All.Select(t => new
        {
            Id = SeedIds.TaxTemplate(t.CountryCode, t.Code),
            t.CountryCode,
            t.Code,
            t.NameKey,
            t.TaxType,
            Status = CatalogStatus.Active,
        }));
    }
}

internal sealed class TaxTemplateRateConfiguration : IEntityTypeConfiguration<TaxTemplateRate>
{
    public void Configure(EntityTypeBuilder<TaxTemplateRate> builder)
    {
        builder.ToTable("TaxTemplateRate", Schemas.Platform, t =>
        {
            t.HasCheckConstraint("CK_TaxTemplateRate_Period", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
            t.HasCheckConstraint("CK_TaxTemplateRate_Rate", "[Rate] BETWEEN 0 AND 100");
        });
        builder.HasKey(x => new { x.TaxTemplateId, x.EffectiveFrom });
        builder.Property(x => x.Rate).HasPrecision(9, 4);
        builder.HasOne<TaxTemplate>().WithMany().HasForeignKey(x => x.TaxTemplateId);

        builder.HasData(TaxCatalog.All.Select(t => new
        {
            TaxTemplateId = SeedIds.TaxTemplate(t.CountryCode, t.Code),
            t.Rate,
            t.EffectiveFrom,
            EffectiveTo = (DateOnly?)null,
        }));
    }
}

internal sealed class SystemRoleTemplateConfiguration : IEntityTypeConfiguration<SystemRoleTemplate>
{
    public void Configure(EntityTypeBuilder<SystemRoleTemplate> builder)
    {
        builder.ToTable("SystemRoleTemplate", Schemas.Platform);
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(30);
        builder.Property(x => x.NameKey).HasMaxLength(100);
        builder.Property(x => x.MaxDiscountPercent).HasPrecision(5, 2);

        builder.HasData(SystemRoles.All.Select(r => new { r.Key, r.NameKey, r.DefaultBranchScope, r.MaxDiscountPercent }));
    }
}

internal sealed class SystemRoleTemplatePermissionConfiguration : IEntityTypeConfiguration<SystemRoleTemplatePermission>
{
    public void Configure(EntityTypeBuilder<SystemRoleTemplatePermission> builder)
    {
        builder.ToTable("SystemRoleTemplatePermission", Schemas.Platform);
        builder.HasKey(x => new { x.TemplateKey, x.PermissionCode });
        builder.Property(x => x.TemplateKey).HasMaxLength(30);
        builder.Property(x => x.PermissionCode).HasMaxLength(100);
        builder.HasOne<SystemRoleTemplate>().WithMany().HasForeignKey(x => x.TemplateKey);
        builder.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode);

        builder.HasData(SystemRoles.All.SelectMany(r => r.Permissions.Select(p => new { TemplateKey = r.Key, PermissionCode = p })));
    }
}

internal sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        builder.ToTable("Subscription", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_Subscription_Period", "[EndAtUtc] > [StartAtUtc]"));
        builder.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId);
        builder.HasOne<Plan>().WithMany().HasForeignKey(x => x.PendingPlanId);
        builder.Ignore(x => x.IsCurrent);

        // SUB-1: at most one current subscription per Activity.
        builder.HasIndex(x => x.ActivityId).IsUnique().HasFilter("[Status] IN ('Trial','Active','GracePeriod')");
    }
}

internal sealed class ActivityLimitOverrideConfiguration : IEntityTypeConfiguration<ActivityLimitOverride>
{
    public void Configure(EntityTypeBuilder<ActivityLimitOverride> builder)
    {
        builder.ToTable("ActivityLimitOverride", Schemas.Platform, t =>
            t.HasCheckConstraint("CK_ActivityLimitOverride_Value", "[Value] IS NULL OR [Value] >= -1"));
        builder.Property(x => x.LimitKey).HasMaxLength(30);
        builder.Property(x => x.Value).HasColumnType("bigint");
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Ignore(x => x.IsUnlimited);
        builder.HasOne<LimitDefinition>().WithMany().HasForeignKey(x => x.LimitKey);
        builder.HasIndex(x => new { x.ActivityId, x.LimitKey }).IsUnique();
    }
}