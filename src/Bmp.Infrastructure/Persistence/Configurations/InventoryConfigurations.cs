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
