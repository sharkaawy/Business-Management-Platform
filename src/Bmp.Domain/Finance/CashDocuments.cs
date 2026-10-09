using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Finance;

/// <summary>ERD §8.3: a draft can still change or go; a posted document has moved the account; a void one was reversed with a reason.</summary>
public enum CashDocumentStatus
{
    Draft,
    Posted,
    Voided,
}

/// <summary>ERD §8.3 (finance.ExpenseCategory / finance.IncomeCategory): a label for reports. Used categories are switched off, never deleted (GEN-5).</summary>
public abstract class CashCategory : TenantEntity, IHasRowVersion, IAudited
{
    protected CashCategory()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public string Code { get; protected set; }

    public string Name { get; protected set; }

    public string? NameAr { get; protected set; }

    public RecordStatus Status { get; protected set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    protected static Result<(string Code, string Name, string? NameAr)> Clean(string code, string name, string? nameAr)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 30)
        {
            errors["Code"] = ["Errors.Categories.CodeInvalid"];
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            errors["Name"] = ["Errors.Categories.NameInvalid"];
        }

        return errors.Count > 0
            ? Error.Validation("MST-1", "Errors.Validation", errors)
            : (Branch.NormalizeCode(code), name.Trim(), string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim());
    }

    public void SetActive(bool active) => Status = active ? RecordStatus.Active : RecordStatus.Inactive;
}

public sealed class ExpenseCategory : CashCategory
{
    private ExpenseCategory()
    {
    }

    public static Result<ExpenseCategory> Create(string code, string name, string? nameAr)
    {
        var clean = Clean(code, name, nameAr);
        return clean.IsFailure
            ? clean.Error
            : new ExpenseCategory { Code = clean.Value.Code, Name = clean.Value.Name, NameAr = clean.Value.NameAr, Status = RecordStatus.Active };
    }
}

public sealed class IncomeCategory : CashCategory
{
    private IncomeCategory()
    {
    }

    public static Result<IncomeCategory> Create(string code, string name, string? nameAr)
    {
        var clean = Clean(code, name, nameAr);
        return clean.IsFailure
            ? clean.Error
            : new IncomeCategory { Code = clean.Value.Code, Name = clean.Value.Name, NameAr = clean.Value.NameAr, Status = RecordStatus.Active };
    }
}

/// <summary>The tax of an expense or income, worked out by the handler from the tax engine (TAX-10) and stored with the document.</summary>
public sealed record CashDocumentTax(Guid? TaxId, TaxType? TaxType, decimal? Rate, Money Net, Money Tax);

/// <summary>
/// ERD §8.3: what expenses and income share. A document is a draft until it is posted: posting takes a gapless number and moves
/// the financial account in the same transaction. A posted document is never edited; a void reverses it with a reason (PAY-7 spirit).
/// </summary>
public abstract class CashDocument : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    protected CashDocument()
    {
        Description = string.Empty;
    }

    public Guid BranchId { get; protected set; }

    /// <summary>The gapless counter value; null while a draft.</summary>
    public long? Number { get; private set; }

    public string? DisplayNumber { get; private set; }

    public Guid CategoryId { get; protected set; }

    public Guid FinancialAccountId { get; protected set; }

    public DateOnly DocumentDate { get; protected set; }

    public Money NetAmount { get; protected set; }

    public Guid? TaxId { get; protected set; }

    public TaxType? TaxType { get; protected set; }

    public decimal? TaxRate { get; protected set; }

    /// <summary>Input tax on an expense, output tax on income (TAX-10).</summary>
    public Money TaxAmount { get; protected set; }

    public Money Total { get; protected set; }

    public CashDocumentStatus Status { get; private set; }

    public string Description { get; protected set; }

    public string? VoidReason { get; private set; }

    public DateTime? PostedAtUtc { get; private set; }

    public DateTime? VoidedAtUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>The direction this kind of document moves its account: an expense takes money out, income brings it in.</summary>
    public abstract AccountDirection Direction { get; }

    protected abstract AccountSourceType SourceType { get; }

    protected Result Fill(Guid branchId, Guid categoryId, Guid accountId, DateOnly date, DateOnly today, string? description, CashDocumentTax tax)
    {
        ArgumentNullException.ThrowIfNull(tax);
        var errors = new Dictionary<string, string[]>();
        if (tax.Net.Amount <= 0)
        {
            errors["Amount"] = ["Errors.CashDocuments.AmountInvalid"];
        }

        if (date > today)
        {
            errors["Date"] = ["Errors.CashDocuments.DateInFuture"];
        }

        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > 500)
        {
            errors["Description"] = ["Errors.CashDocuments.DescriptionInvalid"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("PAY-9", "Errors.Validation", errors);
        }

        BranchId = branchId;
        CategoryId = categoryId;
        FinancialAccountId = accountId;
        DocumentDate = date;
        NetAmount = tax.Net;
        TaxId = tax.TaxId;
        TaxType = tax.TaxType;
        TaxRate = tax.Rate;
        TaxAmount = tax.Tax;
        Total = tax.Net + tax.Tax;
        Description = description!.Trim();
        Status = CashDocumentStatus.Draft;
        return Result.Success();
    }

    public Result CanDelete() =>
        Status == CashDocumentStatus.Draft ? Result.Success() : Error.BusinessRule("PAY-7", "Errors.CashDocuments.Immutable");

    /// <summary>Takes the number (the last step) and moves the account. Only a draft can be posted.</summary>
    public Result<AccountTransaction> Post(long number, string displayNumber, FinancialAccount account, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (Status != CashDocumentStatus.Draft)
        {
            return Error.BusinessRule("PAY-7", "Errors.CashDocuments.NotDraft");
        }

        Number = number;
        DisplayNumber = displayNumber;
        Status = CashDocumentStatus.Posted;
        PostedAtUtc = utcNow;
        return account.Post(Direction, Total, SourceType, Id, DocumentDate);
    }

    /// <summary>A posted document is reversed, never edited: the account gets the opposite movement, and the reason stays.</summary>
    public Result<AccountTransaction> Void(string? reason, FinancialAccount account, DateOnly today, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (Status != CashDocumentStatus.Posted)
        {
            return Error.BusinessRule("PAY-7", "Errors.CashDocuments.NotPosted");
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            return Error.Validation("PAY-7", "Errors.Validation", new Dictionary<string, string[]> { ["Reason"] = ["Errors.CashDocuments.ReasonRequired"] });
        }

        Status = CashDocumentStatus.Voided;
        VoidReason = reason.Trim();
        VoidedAtUtc = utcNow;
        var opposite = Direction == AccountDirection.In ? AccountDirection.Out : AccountDirection.In;
        return account.Post(opposite, Total, SourceType, Id, today);
    }
}

/// <summary>ERD §8.3 (finance.Expense). Input tax is recorded for the tax return (TAX-10).</summary>
public sealed class Expense : CashDocument
{
    private Expense()
    {
    }

    public Guid? SupplierId { get; private set; }

    public override AccountDirection Direction => AccountDirection.Out;

    protected override AccountSourceType SourceType => AccountSourceType.Expense;

    public static Result<Expense> Create(
        Guid branchId, Guid categoryId, Guid? supplierId, Guid accountId, DateOnly date, DateOnly today, string? description, CashDocumentTax tax)
    {
        var expense = new Expense { SupplierId = supplierId };
        var filled = expense.Fill(branchId, categoryId, accountId, date, today, description, tax);
        return filled.IsFailure ? filled.Error : expense;
    }
}

/// <summary>ERD §8.3 (finance.Income): money that is not a sale, with output tax.</summary>
public sealed class Income : CashDocument
{
    private Income()
    {
    }

    public Guid? CustomerId { get; private set; }

    public override AccountDirection Direction => AccountDirection.In;

    protected override AccountSourceType SourceType => AccountSourceType.Income;

    public static Result<Income> Create(
        Guid branchId, Guid categoryId, Guid? customerId, Guid accountId, DateOnly date, DateOnly today, string? description, CashDocumentTax tax)
    {
        var income = new Income { CustomerId = customerId };
        var filled = income.Fill(branchId, categoryId, accountId, date, today, description, tax);
        return filled.IsFailure ? filled.Error : income;
    }
}
