using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Finance;

public sealed record ListFinancialAccountsQuery(bool ActiveOnly = false) : IQuery<Result<IReadOnlyList<FinancialAccountSummary>>>;

public sealed record FinancialAccountSummary(
    Guid Id, FinancialAccountType AccountType, Guid? BranchId, string Code, string Name, string? NameAr, string? BankName, string? AccountNumber, decimal OpeningBalance,
    decimal CurrentBalance, bool IsActive);

/// <summary>PAY-2: a cash box or a bank account that payments post to. <see cref="BranchId"/> null makes it usable from every branch.</summary>
public sealed record CreateFinancialAccountCommand(
    FinancialAccountType AccountType, Guid? BranchId, string Code, string Name, string? NameAr, string? BankName, string? AccountNumber, string? Iban, decimal OpeningBalance)
    : ICommand<Result<Guid>>;

[RequiresPermission(Permissions.Accounts.View)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class ListFinancialAccountsHandler(IAppDbContext db) : IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>>
{
    public async Task<Result<IReadOnlyList<FinancialAccountSummary>>> HandleAsync(ListFinancialAccountsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var activeOnly = request.ActiveOnly;
        var rows = await db.Set<FinancialAccount>().AsNoTracking()
            .Where(a => !activeOnly || a.Status == RecordStatus.Active)
            .OrderBy(a => a.Code)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<FinancialAccountSummary>>(
            [.. rows.Select(a => new FinancialAccountSummary(
                a.Id, a.AccountType, a.BranchId, a.Code, a.Name, a.NameAr, a.BankName, a.AccountNumber, a.OpeningBalance.Amount, a.CurrentBalance.Amount, a.IsActive))]);
    }
}

[RequiresPermission(Permissions.Accounts.Manage)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class CreateFinancialAccountHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateFinancialAccountCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateFinancialAccountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.BranchId is { } branchId && !await db.Set<Branch>().AnyAsync(b => b.Id == branchId, cancellationToken))
        {
            return Error.NotFound("BRN-1", "Errors.Branches.NotFound");
        }

        var account = FinancialAccount.Create(
            request.AccountType, request.BranchId, request.Code, request.Name, request.NameAr, request.BankName, request.AccountNumber, request.Iban, Money.Of(request.OpeningBalance));
        if (account.IsFailure)
        {
            return account.Error;
        }

        var code = account.Value.Code;
        if (await db.Set<FinancialAccount>().AnyAsync(a => a.Code == code, cancellationToken))
        {
            return Error.Conflict("PAY-2", "Errors.Accounts.CodeTaken");
        }

        db.Set<FinancialAccount>().Add(account.Value);
        audit.Record("FinancialAccount.Created", nameof(FinancialAccount), account.Value.Id.ToString(), newValues: new { code, request.AccountType, request.OpeningBalance });
        await db.SaveChangesAsync(cancellationToken);
        return account.Value.Id;
    }
}
