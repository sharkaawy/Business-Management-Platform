using Bmp.Domain.Common;

namespace Bmp.Domain.Core;

public enum CustomerType
{
    Individual,
    Business,
}

/// <summary>The contact fields a customer and a supplier share (ERD §4.3).</summary>
public sealed record PartyDetails(
    string Name, string? NameAr, string? TaxNumber, string? Phone, string? Email, string? AddressLine, string? City, string? Notes);

/// <summary>ERD §4.3 (core.Customer), MST-1, MST-2. Balances are derived from documents, never stored here.</summary>
public sealed class Customer : TenantEntity, IHasRowVersion, IAudited
{
    private Customer()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public CustomerType CustomerType { get; private set; }

    public string? TaxNumber { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public string? AddressLine { get; private set; }

    public string? City { get; private set; }

    /// <summary>Null = no limit (MST-2).</summary>
    public Money? CreditLimit { get; private set; }

    /// <summary>Null = the Activity default (INV-11).</summary>
    public int? PaymentTermDays { get; private set; }

    public RecordStatus Status { get; private set; }

    public string? Notes { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>How many times the credit ledger changed. Bumping it on every credit movement makes two movements of the same customer's credit meet at the row version (RET-5).</summary>
    public int CreditMovements { get; private set; }

    public bool IsActive => Status == RecordStatus.Active;

    public void TouchCredit() => CreditMovements++;

    public static Customer Create(string code, CustomerType type, PartyDetails details, Money? creditLimit, int? paymentTermDays)
    {
        var customer = new Customer { Code = Branch.NormalizeCode(code), Status = RecordStatus.Active };
        customer.Update(type, details, creditLimit, paymentTermDays);
        return customer;
    }

    public void Update(CustomerType type, PartyDetails details, Money? creditLimit, int? paymentTermDays)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.Name);
        CustomerType = type;
        Name = details.Name.Trim();
        NameAr = Clean(details.NameAr);
        TaxNumber = Clean(details.TaxNumber);
        Phone = Clean(details.Phone);
        Email = Clean(details.Email);
        AddressLine = Clean(details.AddressLine);
        City = Clean(details.City);
        Notes = Clean(details.Notes);
        CreditLimit = creditLimit;
        PaymentTermDays = paymentTermDays;
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>ERD §4.3 (core.Supplier): the customer's shape without a credit limit, plus bank details.</summary>
public sealed class Supplier : TenantEntity, IHasRowVersion, IAudited
{
    private Supplier()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public string? TaxNumber { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public string? AddressLine { get; private set; }

    public string? City { get; private set; }

    public int? PaymentTermDays { get; private set; }

    public string? BankDetails { get; private set; }

    public RecordStatus Status { get; private set; }

    public string? Notes { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Supplier Create(string code, PartyDetails details, int? paymentTermDays, string? bankDetails)
    {
        var supplier = new Supplier { Code = Branch.NormalizeCode(code), Status = RecordStatus.Active };
        supplier.Update(details, paymentTermDays, bankDetails);
        return supplier;
    }

    public void Update(PartyDetails details, int? paymentTermDays, string? bankDetails)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.Name);
        Name = details.Name.Trim();
        NameAr = Customer.Clean(details.NameAr);
        TaxNumber = Customer.Clean(details.TaxNumber);
        Phone = Customer.Clean(details.Phone);
        Email = Customer.Clean(details.Email);
        AddressLine = Customer.Clean(details.AddressLine);
        City = Customer.Clean(details.City);
        Notes = Customer.Clean(details.Notes);
        PaymentTermDays = paymentTermDays;
        BankDetails = Customer.Clean(bankDetails);
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;
}
