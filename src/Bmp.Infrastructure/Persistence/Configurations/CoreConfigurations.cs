using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        builder.ToTable("Branch", Schemas.Core, t =>
            t.HasCheckConstraint("CK_Branch_MainIsActive", "[IsMain] = 0 OR [Status] = 'Active'"));
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.Phone).HasMaxLength(30);
        builder.Property(x => x.AddressLine).HasMaxLength(300);
        builder.Property(x => x.City).HasMaxLength(100);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique(); // BRN-2
        builder.HasIndex(x => x.ActivityId).IsUnique().HasFilter("[IsMain] = 1"); // BRN-1
    }
}

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.ToTable("Warehouse", Schemas.Core);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId); // BRN-6
        builder.HasMany(x => x.Locations).WithOne().HasForeignKey(x => x.WarehouseId);
        builder.Navigation(x => x.Locations).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class WarehouseLocationConfiguration : IEntityTypeConfiguration<WarehouseLocation>
{
    public void Configure(EntityTypeBuilder<WarehouseLocation> builder)
    {
        builder.ToTable("WarehouseLocation", Schemas.Core);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);

        builder.HasIndex(x => new { x.ActivityId, x.WarehouseId, x.Code }).IsUnique();
    }
}

internal sealed class ActivityMembershipBranchConfiguration : IEntityTypeConfiguration<ActivityMembershipBranch>
{
    public void Configure(EntityTypeBuilder<ActivityMembershipBranch> builder)
    {
        builder.ToTable("ActivityMembershipBranch", Schemas.Platform);

        builder.HasIndex(x => new { x.ActivityId, x.MembershipId, x.BranchId }).IsUnique();
        builder.HasOne<ActivityMembership>().WithMany().HasForeignKey(x => x.MembershipId);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
    }
}

internal sealed class UnitConfiguration : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> builder)
    {
        builder.ToTable("Unit", Schemas.Core);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(50);
        builder.Property(x => x.NameAr).HasMaxLength(50);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Category", Schemas.Core);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique().HasFilter("[Code] IS NOT NULL");
        builder.HasOne<Category>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TaxConfiguration : IEntityTypeConfiguration<Tax>
{
    public void Configure(EntityTypeBuilder<Tax> builder)
    {
        builder.ToTable("Tax", Schemas.Core);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Ignore(x => x.IsActive);
        builder.Ignore(x => x.IsLinked);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
        builder.HasOne<TaxTemplate>().WithMany().HasForeignKey(x => x.TaxTemplateId);
        builder.HasMany(x => x.Rates).WithOne().HasForeignKey(x => x.TaxId);
        builder.Navigation(x => x.Rates).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class TaxRateVersionConfiguration : IEntityTypeConfiguration<TaxRateVersion>
{
    public void Configure(EntityTypeBuilder<TaxRateVersion> builder)
    {
        builder.ToTable("TaxRateVersion", Schemas.Core, t =>
        {
            t.HasCheckConstraint("CK_TaxRateVersion_Period", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
            t.HasCheckConstraint("CK_TaxRateVersion_Rate", "[Rate] BETWEEN 0 AND 100");
        });
        builder.Property(x => x.Rate).HasColumnType("decimal(9,4)");

        builder.HasIndex(x => new { x.ActivityId, x.TaxId, x.EffectiveFrom }).IsUnique(); // TAX-7
    }
}

internal sealed class TaxExemptionReasonConfiguration : IEntityTypeConfiguration<TaxExemptionReason>
{
    public void Configure(EntityTypeBuilder<TaxExemptionReason> builder)
    {
        builder.ToTable("TaxExemptionReason", Schemas.Core);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Text).HasMaxLength(300);
        builder.Property(x => x.TextAr).HasMaxLength(300);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique(); // TAX-3
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customer", Schemas.Core, t =>
        {
            t.HasCheckConstraint("CK_Customer_CreditLimit", "[CreditLimit] IS NULL OR [CreditLimit] >= 0");
            t.HasCheckConstraint("CK_Customer_PaymentTerm", "[PaymentTermDays] IS NULL OR [PaymentTermDays] >= 0");
        });
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.TaxNumber).HasMaxLength(50);
        builder.Property(x => x.Phone).HasMaxLength(30);
        builder.Property(x => x.Email).HasMaxLength(256);
        builder.Property(x => x.AddressLine).HasMaxLength(300);
        builder.Property(x => x.City).HasMaxLength(100);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique(); // MST-1
    }
}

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Supplier", Schemas.Core, t =>
            t.HasCheckConstraint("CK_Supplier_PaymentTerm", "[PaymentTermDays] IS NULL OR [PaymentTermDays] >= 0"));
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.TaxNumber).HasMaxLength(50);
        builder.Property(x => x.Phone).HasMaxLength(30);
        builder.Property(x => x.Email).HasMaxLength(256);
        builder.Property(x => x.AddressLine).HasMaxLength(300);
        builder.Property(x => x.City).HasMaxLength(100);
        builder.Property(x => x.BankDetails).HasMaxLength(500);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique(); // MST-1
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Product", Schemas.Core, t =>
        {
            t.HasCheckConstraint("CK_Product_ServiceNotTracked", "[ProductType] <> 'Service' OR [TrackInventory] = 0"); // MST-3
            t.HasCheckConstraint("CK_Product_ReorderLevel", "[ReorderLevel] IS NULL OR [ReorderLevel] >= 0");
        });
        builder.Property(x => x.Sku).HasMaxLength(50);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.ReorderLevel).HasColumnType("decimal(18,3)");
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Sku }).IsUnique().HasFilter("[Sku] IS NOT NULL"); // MST-1
        builder.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.BaseUnitId);
        builder.HasOne<Tax>().WithMany().HasForeignKey(x => x.TaxId);
        builder.HasMany(x => x.Units).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Prices).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Units).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(x => x.Prices).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ProductUnitConfiguration : IEntityTypeConfiguration<ProductUnit>
{
    public void Configure(EntityTypeBuilder<ProductUnit> builder)
    {
        builder.ToTable("ProductUnit", Schemas.Core, t =>
            t.HasCheckConstraint("CK_ProductUnit_Factor", "[ConversionFactor] > 0"));
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");
        builder.Property(x => x.Barcode).HasMaxLength(50);

        builder.HasIndex(x => new { x.ActivityId, x.ProductId, x.UnitId }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.Barcode }).IsUnique().HasFilter("[Barcode] IS NOT NULL"); // MST-1
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
    }
}

internal sealed class ProductPriceConfiguration : IEntityTypeConfiguration<ProductPrice>
{
    public void Configure(EntityTypeBuilder<ProductPrice> builder)
    {
        builder.ToTable("ProductPrice", Schemas.Core, t =>
            t.HasCheckConstraint("CK_ProductPrice_Amounts", "[Price] >= 0 AND ([MinPrice] IS NULL OR ([MinPrice] >= 0 AND [MinPrice] <= [Price]))"));

        builder.HasIndex(x => new { x.ActivityId, x.ProductId, x.UnitId }).IsUnique();
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
    }
}

internal sealed class ActivitySettingsConfiguration : IEntityTypeConfiguration<ActivitySettings>
{
    public void Configure(EntityTypeBuilder<ActivitySettings> builder)
    {
        builder.ToTable("ActivitySettings", Schemas.Core, t =>
        {
            t.HasCheckConstraint("CK_ActivitySettings_ReturnWindow", "[ReturnWindowDays] IS NULL OR [ReturnWindowDays] >= 0");
            t.HasCheckConstraint("CK_ActivitySettings_PaymentTerm", "[DefaultPaymentTermDays] >= 0");
        });
        builder.Property(x => x.InvoiceFooterText).HasMaxLength(1000);
        builder.Property(x => x.InvoiceFooterTextAr).HasMaxLength(1000);
        builder.Ignore(x => x.Values);

        builder.HasIndex(x => x.ActivityId).IsUnique(); // one row per Activity
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.ToTable("Attachment", Schemas.Core, t =>
            t.HasCheckConstraint("CK_Attachment_Size", "[SizeBytes] >= 0"));
        builder.Property(x => x.FileName).HasMaxLength(260);
        builder.Property(x => x.ContentType).HasMaxLength(100);
        builder.Property(x => x.StoragePath).HasMaxLength(400);
        builder.Property(x => x.Sha256).HasColumnType("binary(32)");

        // Polymorphic owner: no foreign key, ownership is checked by the handler (ISO-5).
        builder.HasIndex(x => new { x.ActivityId, x.OwnerType, x.OwnerId });
    }
}
