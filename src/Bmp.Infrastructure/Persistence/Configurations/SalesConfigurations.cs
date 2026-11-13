using Bmp.Domain.Core;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class SalesInvoiceConfiguration : IEntityTypeConfiguration<SalesInvoice>
{
    public void Configure(EntityTypeBuilder<SalesInvoice> builder)
    {
        builder.ToTable("Invoice", Schemas.Sales, t =>
        {
            t.HasCheckConstraint("CK_Invoice_Due", "[DueDate] >= [InvoiceDate]"); // INV-11
            t.HasCheckConstraint("CK_Invoice_IssuedHasNumber", "[Status] = 'Draft' OR ([Number] IS NOT NULL AND [DisplayNumber] IS NOT NULL)"); // INV-3
            t.HasCheckConstraint("CK_Invoice_Settled", "[PaidAmount] >= 0 AND [CreditedAmount] >= 0 AND [PaidAmount] + [CreditedAmount] <= [Total]"); // INV-10
            t.HasCheckConstraint("CK_Invoice_CancelNeedsReason", "[Status] <> 'Cancelled' OR ([CancelReason] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL)"); // INV-6
        });
        builder.Property(x => x.Series).HasMaxLength(20);
        builder.Property(x => x.DisplayNumber).HasMaxLength(40);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CustomerName).HasMaxLength(200);
        builder.Property(x => x.CustomerTaxNumber).HasMaxLength(50);
        builder.Property(x => x.CustomerAddress).HasMaxLength(400);
        builder.Property(x => x.CancelReason).HasMaxLength(500);
        builder.Ignore(x => x.Balance);

        builder.HasIndex(x => new { x.ActivityId, x.BranchId, x.Series, x.Number }).IsUnique().HasFilter("[Number] IS NOT NULL"); // INV-3
        builder.HasIndex(x => new { x.ActivityId, x.CustomerId, x.Status });
        builder.HasIndex(x => new { x.ActivityId, x.Status, x.InvoiceDate });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class SalesInvoiceItemConfiguration : IEntityTypeConfiguration<SalesInvoiceItem>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceItem> builder)
    {
        builder.ToTable("InvoiceItem", Schemas.Sales, t =>
        {
            t.HasCheckConstraint("CK_InvoiceItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
            t.HasCheckConstraint("CK_InvoiceItem_Returned", "[ReturnedQuantity] >= 0 AND [ReturnedQuantity] <= [BaseQuantity]"); // RET-2
            t.HasCheckConstraint("CK_InvoiceItem_Discount", "[DiscountAmount] >= 0 AND [DiscountAmount] <= [GrossAmount]"); // INV-8
            t.HasCheckConstraint("CK_InvoiceItem_ExemptReason", "[TaxType] <> 'Exempt' OR [TaxExemptionReasonId] IS NOT NULL OR [TaxExemptionReasonText] IS NOT NULL"); // TAX-3 (the text alone covers lines issued before the rule)
        });
        builder.Property(x => x.Description).HasMaxLength(300);
        builder.Property(x => x.TaxExemptionReasonText).HasMaxLength(300);
        builder.Property(x => x.TaxExemptionReasonTextAr).HasMaxLength(300);
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");
        builder.Property(x => x.TaxRate).HasColumnType("decimal(9,4)");

        builder.HasIndex(x => new { x.ActivityId, x.SalesInvoiceId, x.LineNo }).IsUnique();
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
        builder.HasOne<Tax>().WithMany().HasForeignKey(x => x.TaxId);
        builder.HasOne<TaxExemptionReason>().WithMany().HasForeignKey(x => x.TaxExemptionReasonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    public void Configure(EntityTypeBuilder<SalesReturn> builder)
    {
        builder.ToTable("SalesReturn", Schemas.Sales, t =>
            t.HasCheckConstraint("CK_SalesReturn_Credit", "[CreditApplied] >= 0 AND [CreditUnapplied] >= 0 AND [CreditApplied] + [CreditUnapplied] = [Total]"));
        builder.Property(x => x.Number).HasMaxLength(40);
        builder.Property(x => x.Reason).HasMaxLength(500);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.SalesInvoiceId, x.Status });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId);
        builder.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class SalesReturnItemConfiguration : IEntityTypeConfiguration<SalesReturnItem>
{
    public void Configure(EntityTypeBuilder<SalesReturnItem> builder)
    {
        builder.ToTable("SalesReturnItem", Schemas.Sales, t =>
            t.HasCheckConstraint("CK_SalesReturnItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0"));
        builder.Property(x => x.Description).HasMaxLength(300);
        builder.Property(x => x.ConversionFactor).HasColumnType("decimal(18,6)");
        builder.Property(x => x.TaxRate).HasColumnType("decimal(9,4)");

        builder.HasIndex(x => new { x.ActivityId, x.ReturnId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.SalesInvoiceItemId });
        builder.HasOne<SalesInvoiceItem>().WithMany().HasForeignKey(x => x.SalesInvoiceItemId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        builder.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.LocationId);
    }
}

internal sealed class CreditNoteConfiguration : IEntityTypeConfiguration<CreditNote>
{
    public void Configure(EntityTypeBuilder<CreditNote> builder)
    {
        builder.ToTable("CreditNote", Schemas.Sales, t =>
        {
            t.HasCheckConstraint("CK_CreditNote_Total", "[Total] > 0 AND [Total] = [Subtotal] + [TaxTotal]");
            t.HasCheckConstraint("CK_CreditNote_Credit", "[CreditApplied] >= 0 AND [CreditUnapplied] >= 0 AND [CreditApplied] + [CreditUnapplied] = [Total]"); // RET-5
            t.HasCheckConstraint("CK_CreditNote_AdjustmentNeedsReason", "[Kind] <> 'PriceAdjustment' OR [Reason] IS NOT NULL"); // RET-4
        });
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.DisplayNumber).HasMaxLength(40);
        builder.Property(x => x.Reason).HasMaxLength(500);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique(); // RET-6
        builder.HasIndex(x => new { x.ActivityId, x.CustomerId });
        builder.HasIndex(x => new { x.ActivityId, x.SalesInvoiceId });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId);
        builder.HasOne<SalesReturn>().WithMany().HasForeignKey(x => x.SalesReturnId);
    }
}

internal sealed class CustomerCreditEntryConfiguration : IEntityTypeConfiguration<CustomerCreditEntry>
{
    public void Configure(EntityTypeBuilder<CustomerCreditEntry> builder)
    {
        builder.ToTable("CustomerCreditEntry", Schemas.Sales, t => t.HasCheckConstraint("CK_CustomerCreditEntry_Amount", "[Amount] > 0"));
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(x => x.Signed);

        builder.HasIndex(x => new { x.ActivityId, x.CustomerId });
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasOne<CreditNote>().WithMany().HasForeignKey(x => x.CreditNoteId);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId);
    }
}
