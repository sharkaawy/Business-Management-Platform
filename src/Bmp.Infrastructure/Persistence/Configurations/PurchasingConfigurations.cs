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
