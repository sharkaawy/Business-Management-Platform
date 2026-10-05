using System.Globalization;
using Bmp.Domain.Common;

namespace Bmp.Domain.Numbering;

/// <summary>ERD §3 (core.DocumentSequence), NUM-1.</summary>
public enum DocumentType
{
    Invoice,
    CreditNote,
    PurchaseInvoice,
    SalesReturn,
    PurchaseReturn,
    SalesOrder,
    PurchaseOrder,
    Transfer,
    Adjustment,
    Count,
    Payment,
    Expense,
    Income,
}

/// <summary>
/// One counter per (Activity, Branch?, DocumentType, Series, Year). Rows are created and advanced only by
/// <c>DocumentNumberService</c> with row locks inside the document's transaction (NUM-1, R9), so the entity has no
/// mutators and is not audited (each allocation would be noise).
/// </summary>
public sealed class DocumentSequence : TenantEntity
{
    public const int DefaultPadding = 6;

    private DocumentSequence()
    {
        Series = Prefix = string.Empty;
    }

    /// <summary>NULL = Activity-wide. FK to Branch arrives with the Branch table (Phase 3).</summary>
    public Guid? BranchId { get; private set; }

    public DocumentType DocumentType { get; private set; }

    /// <summary>INV-3. Default <c>''</c>.</summary>
    public string Series { get; private set; }

    /// <summary>0 = not reset yearly.</summary>
    public short Year { get; private set; }

    public string Prefix { get; private set; }

    public byte Padding { get; private set; }

    public long NextNumber { get; private set; }

    /// <summary>NUM-2.</summary>
    public bool IsGapless { get; private set; }

    /// <summary>NUM-2: invoices, credit notes and purchase invoices never skip a number.</summary>
    public static bool IsGaplessByDefault(DocumentType type) =>
        type is DocumentType.Invoice or DocumentType.CreditNote or DocumentType.PurchaseInvoice;

    public static string DefaultPrefix(DocumentType type) => type switch
    {
        DocumentType.Invoice => "INV-",
        DocumentType.CreditNote => "CN-",
        DocumentType.PurchaseInvoice => "PINV-",
        DocumentType.SalesReturn => "SR-",
        DocumentType.PurchaseReturn => "PR-",
        DocumentType.SalesOrder => "SO-",
        DocumentType.PurchaseOrder => "PO-",
        DocumentType.Transfer => "TRF-",
        DocumentType.Adjustment => "ADJ-",
        DocumentType.Count => "CNT-",
        DocumentType.Payment => "PAY-",
        DocumentType.Expense => "EXP-",
        DocumentType.Income => "INC-",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown document type."),
    };

    /// <summary><c>INV-2026-000042</c> when the sequence resets yearly, otherwise <c>INV-000042</c>.</summary>
    public static string Format(string prefix, int year, int padding, long number)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (number < 1)
        {
            throw new DomainException("Document numbers start at 1.");
        }

        var digits = number.ToString(CultureInfo.InvariantCulture).PadLeft(padding, '0');
        return year > 0 ? $"{prefix}{year.ToString(CultureInfo.InvariantCulture)}-{digits}" : $"{prefix}{digits}";
    }
}
