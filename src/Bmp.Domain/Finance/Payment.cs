using Bmp.Domain.Common;

namespace Bmp.Domain.Finance;

/// <summary>PAY-1: a receipt comes from a customer; a disbursement goes to a supplier (or back to a customer).</summary>
public enum PaymentType
{
    Receipt,
    Disbursement,
}

public enum PaymentMethodKind
{
    Cash,
    Bank,
    Card,
    Online,
    Cheque,
    Other,
}

public enum PaymentPartyType
{
    Customer,
    Supplier,
}

/// <summary>PAY-3. Only <see cref="Successful"/> and the refund states move money (PAY-4).</summary>
public enum PaymentStatus
{
    Pending,
    Successful,
    Failed,
    Cancelled,
    Refunded,
    PartiallyRefunded,
}

public enum AllocationTarget
{
    SalesInvoice,
    PurchaseInvoice,
}

/// <summary>
/// ERD §8.2 (finance.Payment), PAY-1..9. A payment is never edited once it is successful (PAY-7): it is only allocated, and
/// reversed by a refund or a void (Phase 7.4). <see cref="AllocatedAmount"/> grows with each allocation and never passes
/// <see cref="Amount"/> (PAY-6); the rest is the party's unallocated credit.
/// </summary>
public sealed class Payment : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private Payment()
    {
        DisplayNumber = string.Empty;
    }

    public Guid BranchId { get; private set; }

    /// <summary>The gapless counter value (NUM-3).</summary>
    public long Number { get; private set; }

    /// <summary>For example <c>PAY-000007</c>.</summary>
    public string DisplayNumber { get; private set; }

    public PaymentType PaymentType { get; private set; }

    public PaymentMethodKind MethodKind { get; private set; }

    public PaymentPartyType PartyType { get; private set; }

    public Guid? CustomerId { get; private set; }

    public Guid? SupplierId { get; private set; }

    public Guid? FinancialAccountId { get; private set; }

    public Money Amount { get; private set; }

    /// <summary>Σ of the allocations; never more than <see cref="Amount"/> (PAY-6).</summary>
    public Money AllocatedAmount { get; private set; }

    /// <summary>Σ of the refunds; never more than <see cref="Amount"/> (PAY-8).</summary>
    public Money RefundedAmount { get; private set; }

    public PaymentStatus Status { get; private set; }

    public DateOnly PaymentDate { get; private set; }

    public string? Reference { get; private set; }

    public string? ChequeNumber { get; private set; }

    public DateOnly? ChequeDueDate { get; private set; }

    public string? Notes { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>What is left to allocate: the party's credit with us (receipt) or our credit with them (disbursement).</summary>
    public Money Unallocated => Amount - AllocatedAmount;

    /// <summary>The party this payment belongs to, whichever side it is.</summary>
    public Guid PartyId => PartyType == PaymentPartyType.Customer ? CustomerId!.Value : SupplierId!.Value;

    /// <summary>
    /// PAY-1..5, PAY-9. Cash, bank and card entered by staff are successful at once; a cheque waits until it clears. The
    /// direction decides the party: a receipt is from a customer, a disbursement is to a supplier or back to a customer.
    /// </summary>
    public static Result<Payment> Create(
        PaymentType type, PaymentMethodKind method, PaymentPartyType partyType, Guid partyId, Guid branchId, Guid accountId, Money amount,
        DateOnly date, DateOnly today, string? reference, string? chequeNumber, DateOnly? chequeDueDate, string? notes, long number, string displayNumber)
    {
        var errors = new Dictionary<string, string[]>();
        if (amount.Amount <= 0)
        {
            errors["Amount"] = ["Errors.Payments.AmountInvalid"];
        }

        if (date > today)
        {
            errors["PaymentDate"] = ["Errors.Payments.DateInFuture"]; // PAY-9
        }

        if (method == PaymentMethodKind.Online)
        {
            errors["Method"] = ["Errors.Payments.OnlineNotManual"]; // PAY-5: online payments arrive through a gateway (Phase 8)
        }

        if (method == PaymentMethodKind.Cheque && (string.IsNullOrWhiteSpace(chequeNumber) || chequeDueDate is null))
        {
            errors["ChequeNumber"] = ["Errors.Payments.ChequeDetailsRequired"];
        }

        if (type == PaymentType.Receipt && partyType != PaymentPartyType.Customer)
        {
            errors["PartyType"] = ["Errors.Payments.PartyInvalid"]; // PAY-1
        }

        if (partyId == Guid.Empty)
        {
            errors["PartyId"] = ["Errors.Payments.PartyRequired"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("PAY-1", "Errors.Validation", errors);
        }

        return new Payment
        {
            BranchId = branchId,
            Number = number,
            DisplayNumber = displayNumber,
            PaymentType = type,
            MethodKind = method,
            PartyType = partyType,
            CustomerId = partyType == PaymentPartyType.Customer ? partyId : null,
            SupplierId = partyType == PaymentPartyType.Supplier ? partyId : null,
            FinancialAccountId = accountId,
            Amount = amount,
            Status = method == PaymentMethodKind.Cheque ? PaymentStatus.Pending : PaymentStatus.Successful, // PAY-5
            PaymentDate = date,
            Reference = Clean(reference),
            ChequeNumber = method == PaymentMethodKind.Cheque ? chequeNumber!.Trim() : null,
            ChequeDueDate = method == PaymentMethodKind.Cheque ? chequeDueDate : null,
            Notes = Clean(notes),
        };
    }

    /// <summary>PAY-5: the cheque cleared, so it is money now. The handler posts it to the account.</summary>
    public Result Clear()
    {
        if (Status != PaymentStatus.Pending)
        {
            return Error.BusinessRule("PAY-3", "Errors.Payments.NotPending");
        }

        Status = PaymentStatus.Successful;
        return Result.Success();
    }

    /// <summary>PAY-3: a pending payment that never became money.</summary>
    public Result Fail(bool cancelled)
    {
        if (Status != PaymentStatus.Pending)
        {
            return Error.BusinessRule("PAY-3", "Errors.Payments.NotPending");
        }

        Status = cancelled ? PaymentStatus.Cancelled : PaymentStatus.Failed;
        return Result.Success();
    }

    /// <summary>
    /// PAY-4, PAY-6: sets part of the payment against an invoice. Only a successful payment can be allocated, and the
    /// allocations together never pass the payment's amount. Changing this row makes two allocations of the same money meet at
    /// the row version, and a CHECK on the table holds the same line.
    /// </summary>
    public Result<PaymentAllocation> Allocate(AllocationTarget target, Guid invoiceId, Money amount, DateTime utcNow)
    {
        if (Status is not (PaymentStatus.Successful or PaymentStatus.PartiallyRefunded))
        {
            return Error.BusinessRule("PAY-4", "Errors.Payments.NotSuccessful");
        }

        if (amount.Amount <= 0)
        {
            return Error.Validation("PAY-6", "Errors.Validation", new Dictionary<string, string[]> { ["Amount"] = ["Errors.Payments.AmountInvalid"] });
        }

        if (amount > Unallocated - RefundedAmount)
        {
            return Error.BusinessRule("PAY-6", "Errors.Payments.ExceedsUnallocated");
        }

        // A receipt settles sales invoices, a payment to a supplier settles purchase invoices; money handed back to a customer settles nothing.
        var expected = PartyType == PaymentPartyType.Customer ? AllocationTarget.SalesInvoice : AllocationTarget.PurchaseInvoice;
        if (target != expected || (PaymentType == PaymentType.Disbursement && PartyType == PaymentPartyType.Customer))
        {
            return Error.BusinessRule("PAY-6", "Errors.Payments.TargetMismatch");
        }

        AllocatedAmount += amount;
        return PaymentAllocation.Create(Id, target, invoiceId, amount, utcNow);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>ERD §8.2 (finance.PaymentAllocation): append-only (PAY-6). A reversal is a negative entry (Phase 7.4).</summary>
public sealed class PaymentAllocation : TenantEntity
{
    private PaymentAllocation()
    {
    }

    public Guid PaymentId { get; private set; }

    public AllocationTarget TargetType { get; private set; }

    public Guid? SalesInvoiceId { get; private set; }

    public Guid? PurchaseInvoiceId { get; private set; }

    public Money Amount { get; private set; }

    public Guid? ReversalOfAllocationId { get; private set; }

    public DateTime AllocatedAtUtc { get; private set; }

    internal static PaymentAllocation Create(Guid paymentId, AllocationTarget target, Guid invoiceId, Money amount, DateTime utcNow) => new()
    {
        PaymentId = paymentId,
        TargetType = target,
        SalesInvoiceId = target == AllocationTarget.SalesInvoice ? invoiceId : null,
        PurchaseInvoiceId = target == AllocationTarget.PurchaseInvoice ? invoiceId : null,
        Amount = amount,
        AllocatedAtUtc = utcNow,
    };
}
