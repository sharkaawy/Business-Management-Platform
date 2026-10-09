using Bmp.Domain.Common;
using Bmp.Domain.Core;

namespace Bmp.Domain.Finance;

public enum FinancialAccountType
{
    Cash,
    Bank,
}

/// <summary>ERD §8.1 (finance.FinancialAccount), E-11, PAY-2: one table for cash boxes and bank accounts. The balance moves only with an <see cref="AccountTransaction"/>.</summary>
public sealed class FinancialAccount : TenantEntity, IHasRowVersion, IAudited
{
    private FinancialAccount()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public FinancialAccountType AccountType { get; private set; }

    /// <summary>Null = usable by every branch of the Activity.</summary>
    public Guid? BranchId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public string? BankName { get; private set; }

    public string? AccountNumber { get; private set; }

    public string? Iban { get; private set; }

    public Money OpeningBalance { get; private set; }

    /// <summary>Maintained with each <see cref="AccountTransaction"/>; reconciled against them.</summary>
    public Money CurrentBalance { get; private set; }

    public RecordStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Result<FinancialAccount> Create(
        FinancialAccountType type, Guid? branchId, string code, string name, string? nameAr, string? bankName, string? accountNumber, string? iban, Money openingBalance)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 30)
        {
            errors["Code"] = ["Errors.Accounts.CodeInvalid"];
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            errors["Name"] = ["Errors.Accounts.NameInvalid"];
        }

        if (type == FinancialAccountType.Bank && (string.IsNullOrWhiteSpace(bankName) || string.IsNullOrWhiteSpace(accountNumber)))
        {
            errors["BankName"] = ["Errors.Accounts.BankDetailsRequired"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("PAY-2", "Errors.Validation", errors);
        }

        return new FinancialAccount
        {
            AccountType = type,
            BranchId = branchId,
            Code = Branch.NormalizeCode(code),
            Name = name.Trim(),
            NameAr = Clean(nameAr),
            BankName = type == FinancialAccountType.Bank ? Clean(bankName) : null,
            AccountNumber = type == FinancialAccountType.Bank ? Clean(accountNumber) : null,
            Iban = type == FinancialAccountType.Bank ? Clean(iban) : null,
            OpeningBalance = openingBalance,
            CurrentBalance = openingBalance,
            Status = RecordStatus.Active,
        };
    }

    /// <summary>PAY-2: cash goes to a cash account; bank, card and cheque go to a bank account; online and other may use either.</summary>
    public bool Accepts(PaymentMethodKind kind) => kind switch
    {
        PaymentMethodKind.Cash => AccountType == FinancialAccountType.Cash,
        PaymentMethodKind.Bank or PaymentMethodKind.Card or PaymentMethodKind.Cheque => AccountType == FinancialAccountType.Bank,
        _ => true,
    };

    /// <summary>Moves the balance and returns the ledger line that explains it.</summary>
    public AccountTransaction Post(AccountDirection direction, Money amount, AccountSourceType source, Guid sourceId, DateOnly date)
    {
        if (amount.Amount <= 0)
        {
            throw new DomainException("An account movement is always positive.");
        }

        CurrentBalance = direction == AccountDirection.In ? CurrentBalance + amount : CurrentBalance - amount;
        return new AccountTransaction(Id, direction, amount, source, sourceId, date, CurrentBalance);
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public enum AccountDirection : short
{
    Out = -1,
    In = 1,
}

public enum AccountSourceType
{
    Payment,
    Expense,
    Income,
    Transfer,
    Opening,
}

/// <summary>ERD §8.1 (finance.AccountTransaction): the append-only cash book. A database trigger rejects UPDATE and DELETE.</summary>
public sealed class AccountTransaction : TenantEntity
{
    private AccountTransaction()
    {
    }

    internal AccountTransaction(Guid accountId, AccountDirection direction, Money amount, AccountSourceType source, Guid sourceId, DateOnly date, Money balanceAfter)
    {
        FinancialAccountId = accountId;
        Direction = (short)direction;
        Amount = amount;
        SourceType = source;
        SourceId = sourceId;
        TransactionDate = date;
        BalanceAfter = balanceAfter;
    }

    public Guid FinancialAccountId { get; private set; }

    public short Direction { get; private set; }

    public Money Amount { get; private set; }

    public AccountSourceType SourceType { get; private set; }

    public Guid SourceId { get; private set; }

    public DateOnly TransactionDate { get; private set; }

    public Money BalanceAfter { get; private set; }
}
