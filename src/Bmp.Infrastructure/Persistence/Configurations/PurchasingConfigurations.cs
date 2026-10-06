using Bmp.Domain.Core;
using Bmp.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("PurchaseOrder", Schemas.Purchasing);
        builder.Property(x => x.Number).HasMaxLength(40);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.SupplierId, x.Status });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PurchaseOrderItemConfiguration : IEntityTypeConfiguration<PurchaseOrderItem>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderItem> builder)
    {
        builder.ToTable("PurchaseOrderItem", Schemas.Purchasing, t =>
        {
            t.HasCheckConstraint("CK_PurchaseOrderItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
            t.HasCheckConstraint("CK_PurchaseOrderItem_Received", "[ReceivedQuantity] >= 0 AND [ReceivedQuantity] <= [BaseQuantity]"); // PUR-3
        });
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");

        builder.HasIndex(x => new { x.ActivityId, x.OrderId, x.LineNo }).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
    }
}

internal sealed class PurchaseInvoiceConfiguration : IEntityTypeConfiguration<PurchaseInvoice>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoice> builder)
    {
        builder.ToTable("PurchaseInvoice", Schemas.Purchasing, t =>
        {
            t.HasCheckConstraint("CK_PurchaseInvoice_Due", "[DueDate] >= [InvoiceDate]"); // INV-11
            t.HasCheckConstraint("CK_PurchaseInvoice_PostedHasNumber", "[Status] <> 'Posted' OR ([Number] IS NOT NULL AND [DisplayNumber] IS NOT NULL)");
            t.HasCheckConstraint("CK_PurchaseInvoice_Settled", "[PaidAmount] >= 0 AND [CreditedAmount] >= 0 AND [PaidAmount] + [CreditedAmount] <= [Total]");
        });
        builder.Property(x => x.Series).HasMaxLength(20);
        builder.Property(x => x.DisplayNumber).HasMaxLength(40);
        builder.Property(x => x.SupplierInvoiceNumber).HasMaxLength(50);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.SupplierName).HasMaxLength(200);
        builder.Property(x => x.SupplierTaxNumber).HasMaxLength(50);
        builder.Property(x => x.SupplierAddress).HasMaxLength(400);
        builder.Ignore(x => x.Balance);

        builder.HasIndex(x => new { x.ActivityId, x.SupplierId, x.SupplierInvoiceNumber }).IsUnique(); // PUR-5
        builder.HasIndex(x => new { x.ActivityId, x.BranchId, x.Series, x.Number }).IsUnique().HasFilter("[Number] IS NOT NULL"); // NUM-2
        builder.HasIndex(x => new { x.ActivityId, x.Status, x.InvoiceDate });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.PurchaseInvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PurchaseInvoiceItemConfiguration : IEntityTypeConfiguration<PurchaseInvoiceItem>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoiceItem> builder)
    {
        builder.ToTable("PurchaseInvoiceItem", Schemas.Purchasing, t =>
        {
            t.HasCheckConstraint("CK_PurchaseInvoiceItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
            t.HasCheckConstraint("CK_PurchaseInvoiceItem_Returned", "[ReturnedQuantity] >= 0 AND [ReturnedQuantity] <= [BaseQuantity]"); // PUR-4
            t.HasCheckConstraint("CK_PurchaseInvoiceItem_Discount", "[DiscountAmount] >= 0 AND [DiscountAmount] <= [GrossAmount]"); // INV-8
        });
        builder.Property(x => x.Description).HasMaxLength(300);
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");
        builder.Property(x => x.TaxRate).HasColumnType("decimal(9,4)");

        builder.HasIndex(x => new { x.ActivityId, x.PurchaseInvoiceId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.PurchaseOrderItemId }).HasFilter("[PurchaseOrderItemId] IS NOT NULL");
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
        builder.HasOne<Tax>().WithMany().HasForeignKey(x => x.TaxId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PurchaseOrderItem>().WithMany().HasForeignKey(x => x.PurchaseOrderItemId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PurchaseReturnConfiguration : IEntityTypeConfiguration<PurchaseReturn>
{
    public void Configure(EntityTypeBuilder<PurchaseReturn> builder)
    {
        builder.ToTable("PurchaseReturn", Schemas.Purchasing, t =>
            t.HasCheckConstraint("CK_PurchaseReturn_Credit", "[CreditApplied] >= 0 AND [CreditUnapplied] >= 0 AND [CreditApplied] + [CreditUnapplied] = [Total]"));
        builder.Property(x => x.Number).HasMaxLength(40);
        builder.Property(x => x.Reason).HasMaxLength(500);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.PurchaseInvoiceId, x.Status });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<PurchaseInvoice>().WithMany().HasForeignKey(x => x.PurchaseInvoiceId);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PurchaseReturnItemConfiguration : IEntityTypeConfiguration<PurchaseReturnItem>
{
    public void Configure(EntityTypeBuilder<PurchaseReturnItem> builder)
    {
        builder.ToTable("PurchaseReturnItem", Schemas.Purchasing, t =>
            t.HasCheckConstraint("CK_PurchaseReturnItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0"));
        builder.Property(x => x.Description).HasMaxLength(300);
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");
        builder.Property(x => x.TaxRate).HasColumnType("decimal(9,4)");

        builder.HasIndex(x => new { x.ActivityId, x.ReturnId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.PurchaseInvoiceItemId });
        builder.HasOne<PurchaseInvoiceItem>().WithMany().HasForeignKey(x => x.PurchaseInvoiceItemId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
    }
}
