using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class FinancialAccountConfiguration : IEntityTypeConfiguration<FinancialAccount>
{
    public void Configure(EntityTypeBuilder<FinancialAccount> builder)
    {
        builder.ToTable("FinancialAccount", Schemas.Finance, t =>
            t.HasCheckConstraint("CK_FinancialAccount_BankDetails", "[AccountType] <> 'Bank' OR ([BankName] IS NOT NULL AND [AccountNumber] IS NOT NULL)")); // PAY-2
        builder.Property(x => x.AccountType).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.BankName).HasMaxLength(100);
        builder.Property(x => x.AccountNumber).HasMaxLength(50);
        builder.Property(x => x.Iban).HasMaxLength(34);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
    }
}

internal sealed class AccountTransactionConfiguration : IEntityTypeConfiguration<AccountTransaction>
{
    public void Configure(EntityTypeBuilder<AccountTransaction> builder)
    {
        builder.ToTable("AccountTransaction", Schemas.Finance, t =>
        {
            t.HasCheckConstraint("CK_AccountTransaction_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_AccountTransaction_Direction", "[Direction] IN (1, -1)");
        });
        builder.Property(x => x.SourceType).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(x => new { x.ActivityId, x.FinancialAccountId, x.TransactionDate });
        builder.HasIndex(x => new { x.ActivityId, x.SourceType, x.SourceId });
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.FinancialAccountId);
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payment", Schemas.Finance, t =>
        {
            t.HasCheckConstraint("CK_Payment_Amount", "[Amount] > 0");
            // PAY-6 / R22: the allocations together never pass the payment, whatever path wrote them.
            t.HasCheckConstraint("CK_Payment_Allocated", "[AllocatedAmount] >= 0 AND [AllocatedAmount] <= [Amount]");
            // PAY-8 / R22: a refund never takes back more than was paid.
            t.HasCheckConstraint("CK_Payment_Refunded", "[RefundedAmount] >= 0 AND [RefundedAmount] <= [Amount]");
            t.HasCheckConstraint(
                "CK_Payment_Party",
                "([PartyType] = 'Customer' AND [CustomerId] IS NOT NULL AND [SupplierId] IS NULL) OR ([PartyType] = 'Supplier' AND [SupplierId] IS NOT NULL AND [CustomerId] IS NULL)");
            t.HasCheckConstraint("CK_Payment_Direction", "[PaymentType] = 'Disbursement' OR [PartyType] = 'Customer' OR [RefundOfPaymentId] IS NOT NULL"); // PAY-1: only a refund of a supplier payment is a receipt from a supplier
            t.HasCheckConstraint("CK_Payment_Settled", "[AllocatedAmount] + [RefundedAmount] <= [Amount]"); // PAY-6, PAY-8
            t.HasCheckConstraint("CK_Payment_Reason", "([RefundOfPaymentId] IS NULL AND [Status] <> 'Voided') OR [Reason] IS NOT NULL"); // PAY-7, PAY-8
            t.HasCheckConstraint("CK_Payment_Account", "[FinancialAccountId] IS NOT NULL OR [Status] IN ('Pending','Failed','Cancelled')"); // PAY-2
            t.HasCheckConstraint("CK_Payment_Cheque", "[MethodKind] <> 'Cheque' OR ([ChequeNumber] IS NOT NULL AND [ChequeDueDate] IS NOT NULL)");
            t.HasCheckConstraint("CK_Payment_ChequeWaits", "[MethodKind] <> 'Cheque' OR [Status] <> 'Pending' OR [AllocatedAmount] = 0"); // PAY-4
        });
        builder.Property(x => x.DisplayNumber).HasMaxLength(40);
        builder.Property(x => x.PaymentType).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.MethodKind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.PartyType).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Reference).HasMaxLength(100);
        builder.Property(x => x.ChequeNumber).HasMaxLength(30);
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Ignore(x => x.Unallocated);
        builder.Ignore(x => x.PartyId);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique(); // NUM-3
        builder.HasIndex(x => new { x.ActivityId, x.CustomerId, x.Status });
        builder.HasIndex(x => new { x.ActivityId, x.SupplierId, x.Status });
        builder.HasIndex(x => new { x.ActivityId, x.FinancialAccountId, x.PaymentDate });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.FinancialAccountId);
        builder.HasIndex(x => x.RefundOfPaymentId).HasFilter("[RefundOfPaymentId] IS NOT NULL");
        builder.HasIndex(x => x.OnlinePaymentTransactionId).IsUnique().HasFilter("[OnlinePaymentTransactionId] IS NOT NULL"); // OPY-5: one payment per online success
        builder.HasOne<Payment>().WithMany().HasForeignKey(x => x.RefundOfPaymentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> builder)
    {
        builder.ToTable("PaymentAllocation", Schemas.Finance, t =>
        {
            t.HasCheckConstraint(
                "CK_PaymentAllocation_Target",
                "([TargetType] = 'SalesInvoice' AND [SalesInvoiceId] IS NOT NULL AND [PurchaseInvoiceId] IS NULL) OR ([TargetType] = 'PurchaseInvoice' AND [PurchaseInvoiceId] IS NOT NULL AND [SalesInvoiceId] IS NULL)");
            t.HasCheckConstraint("CK_PaymentAllocation_Amount", "[Amount] <> 0");
        });
        builder.Property(x => x.TargetType).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(x => new { x.ActivityId, x.PaymentId });
        builder.HasIndex(x => new { x.ActivityId, x.SalesInvoiceId });
        builder.HasIndex(x => new { x.ActivityId, x.PurchaseInvoiceId });
        builder.HasIndex(x => x.ReversalOfAllocationId).IsUnique().HasFilter("[ReversalOfAllocationId] IS NOT NULL");
        builder.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId);
        builder.HasOne<PurchaseInvoice>().WithMany().HasForeignKey(x => x.PurchaseInvoiceId);
        builder.HasOne<PaymentAllocation>().WithMany().HasForeignKey(x => x.ReversalOfAllocationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ExpenseCategoryConfiguration : IEntityTypeConfiguration<ExpenseCategory>
{
    public void Configure(EntityTypeBuilder<ExpenseCategory> builder)
    {
        builder.ToTable("ExpenseCategory", Schemas.Finance);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.IsActive);
        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
    }
}

internal sealed class IncomeCategoryConfiguration : IEntityTypeConfiguration<IncomeCategory>
{
    public void Configure(EntityTypeBuilder<IncomeCategory> builder)
    {
        builder.ToTable("IncomeCategory", Schemas.Finance);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.IsActive);
        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
    }
}

internal static class CashDocumentConfiguration
{
    public static void Configure<T>(EntityTypeBuilder<T> builder, string table)
        where T : CashDocument
    {
        builder.ToTable(table, Schemas.Finance, t =>
        {
            t.HasCheckConstraint($"CK_{table}_Amounts", "[NetAmount] > 0 AND [TaxAmount] >= 0 AND [Total] = [NetAmount] + [TaxAmount]");
            t.HasCheckConstraint($"CK_{table}_PostedHasNumber", "[Status] = 'Draft' OR ([Number] IS NOT NULL AND [DisplayNumber] IS NOT NULL)");
            t.HasCheckConstraint($"CK_{table}_VoidNeedsReason", "[Status] <> 'Voided' OR ([VoidReason] IS NOT NULL AND [VoidedAtUtc] IS NOT NULL)");
        });
        builder.Property(x => x.DisplayNumber).HasMaxLength(40);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.VoidReason).HasMaxLength(500);
        builder.Property(x => x.TaxRate).HasColumnType("decimal(9,4)");
        builder.Ignore(x => x.Direction);

        builder.HasIndex(x => new { x.ActivityId, x.Number }).IsUnique().HasFilter("[Number] IS NOT NULL");
        builder.HasIndex(x => new { x.ActivityId, x.Status, x.DocumentDate });
        builder.HasIndex(x => new { x.ActivityId, x.FinancialAccountId });
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.FinancialAccountId);
        builder.HasOne<Tax>().WithMany().HasForeignKey(x => x.TaxId);
    }
}

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        CashDocumentConfiguration.Configure(builder, "Expense");
        builder.HasOne<ExpenseCategory>().WithMany().HasForeignKey(x => x.CategoryId);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId);
    }
}

internal sealed class IncomeConfiguration : IEntityTypeConfiguration<Income>
{
    public void Configure(EntityTypeBuilder<Income> builder)
    {
        CashDocumentConfiguration.Configure(builder, "Income");
        builder.HasOne<IncomeCategory>().WithMany().HasForeignKey(x => x.CategoryId);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
    }
}
