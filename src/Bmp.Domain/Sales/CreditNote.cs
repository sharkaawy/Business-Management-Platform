using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Sales;

/// <summary>How a credit note came about: goods came back (RET-4), or the price was adjusted without goods (RET-4).</summary>
public enum CreditNoteKind
{
    Return,
    PriceAdjustment,
}

/// <summary>
/// ERD §6 (sales.CreditNote), RET-4..6. Issued once and never edited or cancelled (RET-6); a mistake is answered with a debit
/// adjustment, not by undoing it. It reduces the invoice's balance, and what the invoice cannot absorb becomes customer credit (RET-5).
/// </summary>
public sealed class CreditNote : TenantEntity, IAudited, IBranchScoped
{
    private CreditNote()
    {
        DisplayNumber = string.Empty;
    }

    public Guid BranchId { get; private set; }

    public CreditNoteKind Kind { get; private set; }

    /// <summary>The gapless counter value (RET-6).</summary>
    public long Number { get; private set; }

    /// <summary>For example <c>CN-000007</c>.</summary>
    public string DisplayNumber { get; private set; }

    public Guid CustomerId { get; private set; }

    public Guid SalesInvoiceId { get; private set; }

    /// <summary>Set when the note was issued by posting a return.</summary>
    public Guid? SalesReturnId { get; private set; }

    public DateOnly IssueDate { get; private set; }

    public string? Reason { get; private set; }

    public Money Subtotal { get; private set; }

    public Money TaxTotal { get; private set; }

    public Money Total { get; private set; }

    /// <summary>The part that reduced the invoice's balance.</summary>
    public Money CreditApplied { get; private set; }

    /// <summary>The part the invoice could not absorb: it went to the customer's credit (RET-5).</summary>
    public Money CreditUnapplied { get; private set; }

    public DateTime IssuedAtUtc { get; private set; }

    public Guid IssuedBy { get; private set; }

    /// <summary>A note issued by a return: the totals are the return's own.</summary>
    public static CreditNote ForReturn(
        long number, string displayNumber, Guid branchId, Guid customerId, Guid invoiceId, Guid returnId, DateOnly date, string? reason,
        Money subtotal, Money tax, Money applied, Money unapplied, Guid userId, DateTime utcNow) =>
        Build(CreditNoteKind.Return, number, displayNumber, branchId, customerId, invoiceId, returnId, date, reason, subtotal, tax, applied, unapplied, userId, utcNow);

    /// <summary>RET-4: a price adjustment with no goods. A reason is mandatory.</summary>
    public static Result<CreditNote> ForAdjustment(
        long number, string displayNumber, Guid branchId, Guid customerId, Guid invoiceId, DateOnly date, string? reason,
        Money subtotal, Money tax, Money applied, Money unapplied, Guid userId, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            return Error.Validation("RET-4", "Errors.Validation", new Dictionary<string, string[]> { ["Reason"] = ["Errors.CreditNotes.ReasonRequired"] });
        }

        if (subtotal.Amount <= 0)
        {
            return Error.Validation("RET-4", "Errors.Validation", new Dictionary<string, string[]> { ["Amount"] = ["Errors.CreditNotes.AmountInvalid"] });
        }

        return Build(CreditNoteKind.PriceAdjustment, number, displayNumber, branchId, customerId, invoiceId, null, date, reason, subtotal, tax, applied, unapplied, userId, utcNow);
    }

    private static CreditNote Build(
        CreditNoteKind kind, long number, string displayNumber, Guid branchId, Guid customerId, Guid invoiceId, Guid? returnId, DateOnly date, string? reason,
        Money subtotal, Money tax, Money applied, Money unapplied, Guid userId, DateTime utcNow) => new()
    {
        Kind = kind,
        Number = number,
        DisplayNumber = displayNumber,
        BranchId = branchId,
        CustomerId = customerId,
        SalesInvoiceId = invoiceId,
        SalesReturnId = returnId,
        IssueDate = date,
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
        Subtotal = subtotal,
        TaxTotal = tax,
        Total = subtotal + tax,
        CreditApplied = applied,
        CreditUnapplied = unapplied,
        IssuedAtUtc = utcNow,
        IssuedBy = userId,
    };
}

public enum CustomerCreditEntryType
{
    /// <summary>A credit note the invoice could not absorb (RET-5).</summary>
    Earned,

    /// <summary>Credit used to settle another invoice.</summary>
    Applied,

    /// <summary>Credit paid back as an outgoing payment (Phase 7).</summary>
    Refunded,
}

/// <summary>
/// RET-5: one line of a customer's credit ledger. Amounts are positive; the type gives the sign. The balance is derived from
/// the entries and never stored, so it can always be audited.
/// </summary>
public sealed class CustomerCreditEntry : TenantEntity, IAudited
{
    private CustomerCreditEntry()
    {
    }

    public Guid CustomerId { get; private set; }

    public CustomerCreditEntryType Type { get; private set; }

    public Money Amount { get; private set; }

    public Guid? CreditNoteId { get; private set; }

    /// <summary>The invoice the credit was applied to.</summary>
    public Guid? SalesInvoiceId { get; private set; }

    public DateOnly EntryDate { get; private set; }

    public static CustomerCreditEntry Earned(Guid customerId, Money amount, Guid creditNoteId, DateOnly date) =>
        new() { CustomerId = customerId, Type = CustomerCreditEntryType.Earned, Amount = amount, CreditNoteId = creditNoteId, EntryDate = date };

    public static CustomerCreditEntry AppliedTo(Guid customerId, Money amount, Guid invoiceId, DateOnly date) =>
        new() { CustomerId = customerId, Type = CustomerCreditEntryType.Applied, Amount = amount, SalesInvoiceId = invoiceId, EntryDate = date };

    /// <summary>What this entry adds to (+) or takes from (−) the balance.</summary>
    public Money Signed => Type == CustomerCreditEntryType.Earned ? Amount : Money.Zero - Amount;
}
