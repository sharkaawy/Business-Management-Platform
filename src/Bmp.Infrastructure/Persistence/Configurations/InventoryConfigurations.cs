using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

/// <summary>ERD E-5: the nullable <c>LocationId</c> takes part in the unique key through a persisted computed column (R12).</summary>
internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public const string LocationKeyColumn = "LocationKey";

    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("StockBalance", Schemas.Inventory, t =>
            t.HasCheckConstraint("CK_StockBalance_Reserved", "[ReservedQuantity] >= 0")); // RSV-1
        builder.Ignore(x => x.AvailableQuantity);

        builder.Property<Guid>(LocationKeyColumn)
            .HasComputedColumnSql("ISNULL([LocationId], '00000000-0000-0000-0000-000000000000')", stored: true);

        builder.HasIndex(nameof(StockBalance.ActivityId), nameof(StockBalance.WarehouseId), nameof(StockBalance.ProductId), LocationKeyColumn)
            .IsUnique();
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
    }
}

internal sealed class StockValuationConfiguration : IEntityTypeConfiguration<StockValuation>
{
    public void Configure(EntityTypeBuilder<StockValuation> builder)
    {
        builder.ToTable("StockValuation", Schemas.Inventory);

        builder.HasIndex(x => new { x.ActivityId, x.WarehouseId, x.ProductId }).IsUnique();
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        const string ins = "'PurchaseReceipt','SalesReturn','TransferIn','AdjustmentIn','OpeningBalance','StockCountIn'";
        const string outs = "'Sale','PurchaseReturn','TransferOut','AdjustmentOut','StockCountOut'";

        builder.ToTable("StockMovement", Schemas.Inventory, t =>
        {
            t.HasCheckConstraint("CK_StockMovement_Quantity", "[Quantity] > 0"); // STK-4
            t.HasCheckConstraint("CK_StockMovement_Direction", $"([Direction] = 1 AND [MovementType] IN ({ins})) OR ([Direction] = -1 AND [MovementType] IN ({outs}))");
        });
        builder.Property(x => x.ReferenceType).HasMaxLength(32);

        builder.HasIndex(x => new { x.ActivityId, x.WarehouseId, x.ProductId, x.OccurredAtUtc });
        builder.HasIndex(x => new { x.ActivityId, x.ReferenceType, x.ReferenceId });
        builder.HasIndex(x => x.ReversalOfMovementId).IsUnique().HasFilter("[ReversalOfMovementId] IS NOT NULL"); // STK-3

        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
        builder.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.ReversalOfMovementId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        builder.ToTable("StockAdjustment", Schemas.Inventory);
        builder.Property(x => x.Number).HasMaxLength(40);
        builder.Property(x => x.ReasonNote).HasMaxLength(500);
        builder.Property(x => x.RejectedReason).HasMaxLength(500);

        // The approver may equal the creator when the Activity allows it (ROL-5), so this is a service rule, not a CHECK.
        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.WarehouseId, x.Status });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.AdjustmentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StockAdjustmentItemConfiguration : IEntityTypeConfiguration<StockAdjustmentItem>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentItem> builder)
    {
        builder.ToTable("StockAdjustmentItem", Schemas.Inventory, t =>
            t.HasCheckConstraint("CK_StockAdjustmentItem_Difference", "[QuantityDifference] <> 0 AND [BaseQuantityDifference] <> 0"));
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");
        builder.Property(x => x.Notes).HasMaxLength(300);

        builder.HasIndex(x => new { x.ActivityId, x.AdjustmentId, x.LineNo }).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
    }
}

internal sealed class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> builder)
    {
        builder.ToTable("StockTransfer", Schemas.Inventory, t =>
            t.HasCheckConstraint("CK_StockTransfer_Warehouses", "[SourceWarehouseId] <> [DestinationWarehouseId]")); // TRF-1
        builder.Property(x => x.Number).HasMaxLength(40);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.Status });
        // TRF-4: a transfer is reversed once (a cancelled reverse transfer can be replaced, so the cancelled ones are exempt).
        builder.HasIndex(x => x.ReversalOfTransferId).IsUnique().HasFilter("[ReversalOfTransferId] IS NOT NULL AND [Status] <> 'Cancelled'");
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.SourceWarehouseId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.DestinationWarehouseId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<StockTransfer>().WithMany().HasForeignKey(x => x.ReversalOfTransferId).OnDelete(DeleteBehavior.NoAction);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StockTransferItemConfiguration : IEntityTypeConfiguration<StockTransferItem>
{
    public void Configure(EntityTypeBuilder<StockTransferItem> builder)
    {
        builder.ToTable("StockTransferItem", Schemas.Inventory, t =>
            t.HasCheckConstraint("CK_StockTransferItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0"));
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");

        builder.HasIndex(x => new { x.ActivityId, x.TransferId, x.LineNo }).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.SourceLocationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.DestinationLocationId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class StockCountConfiguration : IEntityTypeConfiguration<StockCount>
{
    public void Configure(EntityTypeBuilder<StockCount> builder)
    {
        builder.ToTable("StockCount", Schemas.Inventory);
        builder.Property(x => x.Number).HasMaxLength(40);
        builder.Ignore(x => x.IsOpen);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique();
        // CNT-4, R9b: one open count per warehouse, enforced by the database as well as the handler.
        builder.HasIndex(x => new { x.ActivityId, x.WarehouseId }).IsUnique()
            .HasFilter("[Status] IN ('Draft', 'InProgress', 'Submitted')");
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.CountId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StockCountItemConfiguration : IEntityTypeConfiguration<StockCountItem>
{
    public const string LocationKeyColumn = "LocationKey";

    public void Configure(EntityTypeBuilder<StockCountItem> builder)
    {
        builder.ToTable("StockCountItem", Schemas.Inventory, t =>
            t.HasCheckConstraint("CK_StockCountItem_Counted", "[CountedQuantity] IS NULL OR [CountedQuantity] >= 0"));

        builder.Property<Guid>(LocationKeyColumn)
            .HasComputedColumnSql("ISNULL([LocationId], '00000000-0000-0000-0000-000000000000')", stored: true);
        builder.HasIndex(nameof(StockCountItem.ActivityId), nameof(StockCountItem.CountId), nameof(StockCountItem.ProductId), LocationKeyColumn).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
    }
}

internal sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> builder)
    {
        builder.ToTable("StockReservation", Schemas.Inventory, t =>
            t.HasCheckConstraint("CK_StockReservation_Quantity", "[Quantity] > 0"));

        builder.HasIndex(x => new { x.ActivityId, x.WarehouseId, x.ProductId, x.Status });
        builder.HasIndex(x => new { x.ActivityId, x.SalesOrderItemId });
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
    }
}
