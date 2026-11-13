using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Numbering;
using Bmp.Domain.Taxation;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Finance;

// ---- Categories (ERD §8.3) ----------------------------------------------------------------------------------------

public sealed record CashCategoryView(Guid Id, string Code, string Name, string? NameAr, bool IsActive);

public sealed record ListExpenseCategoriesQuery : IQuery<Result<IReadOnlyList<CashCategoryView>>>;

public sealed record CreateExpenseCategoryCommand(string Code, string Name, string? NameAr) : ICommand<Result<Guid>>;

public sealed record SetExpenseCategoryStatusCommand(Guid Id, bool Active) : ICommand<Result>;

public sealed record ListIncomeCategoriesQuery : IQuery<Result<IReadOnlyList<CashCategoryView>>>;

public sealed record CreateIncomeCategoryCommand(string Code, string Name, string? NameAr) : ICommand<Result<Guid>>;

public sealed record SetIncomeCategoryStatusCommand(Guid Id, bool Active) : ICommand<Result>;

// ---- Expenses and income ------------------------------------------------------------------------------------------

public sealed record CashDocumentView(
    Guid Id, string? DisplayNumber, CashDocumentStatus Status, DateOnly DocumentDate, Guid BranchId, Guid CategoryId, string CategoryName, Guid? PartyId, string? PartyName,
    Guid FinancialAccountId, string AccountName, decimal NetAmount, decimal TaxAmount, decimal Total, Guid? TaxId, string Description, string? VoidReason);

/// <summary>An expense as a draft. The amount is before tax; the tax (input tax, TAX-10) comes from the chosen tax at the expense date.</summary>
public sealed record CreateExpenseCommand(Guid BranchId, Guid CategoryId, Guid? SupplierId, Guid FinancialAccountId, DateOnly? Date, decimal Amount, Guid? TaxId, string? Description)
    : ICommand<Result<Guid>>;

public sealed record PostExpenseCommand(Guid Id) : ICommand<Result>;

public sealed record VoidExpenseCommand(Guid Id, string? Reason) : ICommand<Result>;

public sealed record DeleteExpenseCommand(Guid Id) : ICommand<Result>;

public sealed record ListExpensesQuery(CashDocumentStatus? Status = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<CashDocumentView>>>;

public sealed record GetExpenseQuery(Guid Id) : IQuery<Result<CashDocumentView>>;

/// <summary>Income that is not a sale. The amount is before tax; the tax is output tax (TAX-10).</summary>
public sealed record CreateIncomeCommand(Guid BranchId, Guid CategoryId, Guid? CustomerId, Guid FinancialAccountId, DateOnly? Date, decimal Amount, Guid? TaxId, string? Description)
    : ICommand<Result<Guid>>;

public sealed record PostIncomeCommand(Guid Id) : ICommand<Result>;

public sealed record VoidIncomeCommand(Guid Id, string? Reason) : ICommand<Result>;

public sealed record DeleteIncomeCommand(Guid Id) : ICommand<Result>;

public sealed record ListIncomeQuery(CashDocumentStatus? Status = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<CashDocumentView>>>;

public sealed record GetIncomeQuery(Guid Id) : IQuery<Result<CashDocumentView>>;

internal sealed record NewCashDocument(Guid BranchId, Guid CategoryId, Guid FinancialAccountId, DateOnly? Date, decimal Amount, Guid? TaxId, string? Description);

internal static class CashDocumentSupport
{
    public static async Task<Result<Guid>> CreateCategoryAsync<T>(IAppDbContext db, IAuditWriter audit, Result<T> category, string code, CancellationToken cancellationToken)
        where T : CashCategory
    {
        if (category.IsFailure)
        {
            return category.Error;
        }

        var normalized = category.Value.Code;
        if (await db.Set<T>().AnyAsync(c => c.Code == normalized, cancellationToken))
        {
            return Error.Conflict("MST-1", "Errors.Categories.CodeTaken");
        }

        db.Set<T>().Add(category.Value);
        audit.Record(typeof(T).Name + ".Created", typeof(T).Name, category.Value.Id.ToString(), newValues: new { code });
        await db.SaveChangesAsync(cancellationToken);
        return category.Value.Id;
    }

    public static async Task<Result<IReadOnlyList<CashCategoryView>>> ListCategoriesAsync<T>(IAppDbContext db, CancellationToken cancellationToken)
        where T : CashCategory
    {
        var rows = await db.Set<T>().AsNoTracking().OrderBy(c => c.Code).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<CashCategoryView>>([.. rows.Select(c => new CashCategoryView(c.Id, c.Code, c.Name, c.NameAr, c.IsActive))]);
    }

    public static async Task<Result> SetCategoryStatusAsync<T>(IAppDbContext db, IAuditWriter audit, Guid id, bool active, CancellationToken cancellationToken)
        where T : CashCategory
    {
        var category = await db.Set<T>().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null)
        {
            return Error.NotFound("MST-1", "Errors.Categories.NotFound");
        }

        category.SetActive(active);
        audit.Record(typeof(T).Name + (active ? ".Activated" : ".Deactivated"), typeof(T).Name, id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>Resolves the category, account, date and tax for a new document; the factory then builds the aggregate.</summary>
    public static async Task<Result<Guid>> CreateAsync<TDoc, TCat>(
        IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, ITaxRateResolver taxRates, IAuditWriter audit, NewCashDocument request,
        Func<DateOnly, DateOnly, CashDocumentTax, Result<TDoc>> factory, CancellationToken cancellationToken)
        where TDoc : CashDocument
        where TCat : CashCategory
    {
        if (!await branches.CanAccessAsync(request.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var categoryId = request.CategoryId;
        if (!await db.Set<TCat>().AnyAsync(c => c.Id == categoryId && c.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("MST-1", "Errors.Categories.NotFound");
        }

        var accountId = request.FinancialAccountId;
        var account = await db.Set<FinancialAccount>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("PAY-2", "Errors.Accounts.NotFound");
        }

        if (!account.IsActive || (account.BranchId is { } accountBranch && accountBranch != request.BranchId))
        {
            return Error.BusinessRule("PAY-2", "Errors.Payments.AccountNotAllowed");
        }

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var date = request.Date ?? today;
        var net = Money.Of(request.Amount);
        var tax = new CashDocumentTax(null, null, null, net, Money.Zero);
        if (request.TaxId is { } taxId)
        {
            if (!await db.Set<Tax>().AnyAsync(t => t.Id == taxId && t.Status == RecordStatus.Active, cancellationToken))
            {
                return Error.BusinessRule("TAX-8", "Errors.CashDocuments.TaxInactive"); // a switched-off tax takes no new documents
            }

            var rate = await taxRates.ResolveAsync(taxId, date, cancellationToken); // TAX-7: the rate in force on the document date
            if (rate.IsFailure)
            {
                return rate.Error;
            }

            if (net.Amount > 0)
            {
                var taxed = TaxCalculator.Calculate(net, rate.Value.TaxType, rate.Value.Rate, pricesIncludeTax: false);
                if (taxed.IsFailure)
                {
                    return taxed.Error;
                }

                tax = new CashDocumentTax(taxId, rate.Value.TaxType, rate.Value.Rate, taxed.Value.Net, taxed.Value.Tax);
            }
        }

        var document = factory(date, today, tax);
        if (document.IsFailure)
        {
            return document.Error;
        }

        db.Set<TDoc>().Add(document.Value);
        audit.Record(typeof(TDoc).Name + ".Created", typeof(TDoc).Name, document.Value.Id.ToString(), newValues: new { Net = net.Amount, Tax = tax.Tax.Amount });
        await db.SaveChangesAsync(cancellationToken);
        return document.Value.Id;
    }

    public static async Task<Result> PostAsync<TDoc>(
        IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, IClock clock, IAuditWriter audit, Guid id, DocumentType type, CancellationToken cancellationToken)
        where TDoc : CashDocument
    {
        var document = await db.Set<TDoc>().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return Error.NotFound("PAY-7", "Errors.CashDocuments.NotFound");
        }

        if (!await branches.CanAccessAsync(document.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        if (document.Status != CashDocumentStatus.Draft)
        {
            return Error.BusinessRule("PAY-7", "Errors.CashDocuments.NotDraft");
        }

        var account = await db.Set<FinancialAccount>().SingleAsync(a => a.Id == document.FinancialAccountId, cancellationToken);
        if (!account.IsActive)
        {
            return Error.BusinessRule("PAY-2", "Errors.Payments.AccountNotAllowed");
        }

        // The number is taken last, after everything that can fail, so a rollback releases it (gapless).
        var display = await numbers.NextAsync(type, document.BranchId, cancellationToken: cancellationToken);
        var posted = document.Post(PurchaseInvoiceSupport.CounterOf(display), display, account, clock.UtcNow.UtcDateTime);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        db.Set<AccountTransaction>().Add(posted.Value);
        audit.Record(typeof(TDoc).Name + ".Posted", typeof(TDoc).Name, id.ToString(), newValues: new { display, document.Total.Amount });
        return await SaveAsync(db, cancellationToken);
    }

    public static async Task<Result> VoidAsync<TDoc>(
        IAppDbContext db, IBranchAccess branches, ITenantContext tenant, IClock clock, IAuditWriter audit, Guid id, string? reason, CancellationToken cancellationToken)
        where TDoc : CashDocument
    {
        var document = await db.Set<TDoc>().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return Error.NotFound("PAY-7", "Errors.CashDocuments.NotFound");
        }

        if (!await branches.CanAccessAsync(document.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var account = await db.Set<FinancialAccount>().SingleAsync(a => a.Id == document.FinancialAccountId, cancellationToken);
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var voided = document.Void(reason, account, today, clock.UtcNow.UtcDateTime);
        if (voided.IsFailure)
        {
            return voided.Error;
        }

        db.Set<AccountTransaction>().Add(voided.Value);
        audit.Record(typeof(TDoc).Name + ".Voided", typeof(TDoc).Name, id.ToString(), reason: reason);
        return await SaveAsync(db, cancellationToken);
    }

    public static async Task<Result> DeleteAsync<TDoc>(IAppDbContext db, IBranchAccess branches, IAuditWriter audit, Guid id, CancellationToken cancellationToken)
        where TDoc : CashDocument
    {
        var document = await db.Set<TDoc>().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return Error.NotFound("PAY-7", "Errors.CashDocuments.NotFound");
        }

        if (!await branches.CanAccessAsync(document.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var deletable = document.CanDelete();
        if (deletable.IsFailure)
        {
            return deletable;
        }

        db.Set<TDoc>().Remove(document);
        audit.Record(typeof(TDoc).Name + ".Deleted", typeof(TDoc).Name, id.ToString());
        return await SaveAsync(db, cancellationToken);
    }

    public static async Task<Result<IReadOnlyList<CashDocumentView>>> ListAsync<TDoc, TCat>(
        IAppDbContext db, CashDocumentStatus? status, Func<TDoc, Guid?> party, Func<Task<Dictionary<Guid, string>>> partyNames, CancellationToken cancellationToken,
        PageRequest? page = null)
        where TDoc : CashDocument
        where TCat : CashCategory
    {
        var rows = await db.Set<TDoc>().AsNoTracking().Where(d => status == null || d.Status == status)
            .OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Id)
            .SliceAsync(page, cancellationToken);
        return Result.Success(rows.Wrap(await ToViewsAsync<TDoc, TCat>(db, [.. rows.Rows], party, await partyNames(), cancellationToken)));
    }

    public static async Task<Result<CashDocumentView>> GetAsync<TDoc, TCat>(
        IAppDbContext db, Guid id, Func<TDoc, Guid?> party, Func<Task<Dictionary<Guid, string>>> partyNames, CancellationToken cancellationToken)
        where TDoc : CashDocument
        where TCat : CashCategory
    {
        var row = await db.Set<TDoc>().AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (row is null)
        {
            return Error.NotFound("PAY-7", "Errors.CashDocuments.NotFound");
        }

        return (await ToViewsAsync<TDoc, TCat>(db, [row], party, await partyNames(), cancellationToken)).Single();
    }

    private static async Task<List<CashDocumentView>> ToViewsAsync<TDoc, TCat>(
        IAppDbContext db, List<TDoc> rows, Func<TDoc, Guid?> party, Dictionary<Guid, string> names, CancellationToken cancellationToken)
        where TDoc : CashDocument
        where TCat : CashCategory
    {
        var categories = await db.Set<TCat>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var accounts = await db.Set<FinancialAccount>().AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);
        return
        [
            .. rows.Select(d =>
            {
                var partyId = party(d);
                return new CashDocumentView(
                    d.Id, d.DisplayNumber, d.Status, d.DocumentDate, d.BranchId, d.CategoryId, categories.GetValueOrDefault(d.CategoryId, string.Empty), partyId,
                    partyId is { } p ? names.GetValueOrDefault(p) : null, d.FinancialAccountId, accounts.GetValueOrDefault(d.FinancialAccountId, string.Empty),
                    d.NetAmount.Amount, d.TaxAmount.Amount, d.Total.Amount, d.TaxId, d.Description, d.VoidReason);
            }),
        ];
    }

    private static async Task<Result> SaveAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.CashDocuments.Changed");
        }

        return Result.Success();
    }
}

// ---- Expense handlers ---------------------------------------------------------------------------------------------

[RequiresPermission(Permissions.Expenses.View)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class ListExpenseCategoriesHandler(IAppDbContext db) : IHandler<ListExpenseCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>>
{
    public Task<Result<IReadOnlyList<CashCategoryView>>> HandleAsync(ListExpenseCategoriesQuery request, CancellationToken cancellationToken = default) =>
        CashDocumentSupport.ListCategoriesAsync<ExpenseCategory>(db, cancellationToken);
}

[RequiresPermission(Permissions.Expenses.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class CreateExpenseCategoryHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateExpenseCategoryCommand, Result<Guid>>
{
    public Task<Result<Guid>> HandleAsync(CreateExpenseCategoryCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.CreateCategoryAsync(db, audit, ExpenseCategory.Create(request.Code, request.Name, request.NameAr), request.Code, cancellationToken);
    }
}

[RequiresPermission(Permissions.Expenses.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class SetExpenseCategoryStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetExpenseCategoryStatusCommand, Result>
{
    public Task<Result> HandleAsync(SetExpenseCategoryStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.SetCategoryStatusAsync<ExpenseCategory>(db, audit, request.Id, request.Active, cancellationToken);
    }
}

[RequiresPermission(Permissions.Expenses.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class CreateExpenseHandler(IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, ITaxRateResolver taxRates, IAuditWriter audit)
    : IHandler<CreateExpenseCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateExpenseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.SupplierId is { } supplierId && !await db.Set<Supplier>().AnyAsync(s => s.Id == supplierId, cancellationToken))
        {
            return Error.NotFound("MST-1", "Errors.Suppliers.NotFound");
        }

        return await CashDocumentSupport.CreateAsync<Expense, ExpenseCategory>(
            db, clock, tenant, branches, taxRates, audit,
            new NewCashDocument(request.BranchId, request.CategoryId, request.FinancialAccountId, request.Date, request.Amount, request.TaxId, request.Description),
            (date, today, tax) => Expense.Create(request.BranchId, request.CategoryId, request.SupplierId, request.FinancialAccountId, date, today, request.Description, tax),
            cancellationToken);
    }
}

[RequiresPermission(Permissions.Expenses.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class PostExpenseHandler(IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, IClock clock, IAuditWriter audit) : IHandler<PostExpenseCommand, Result>
{
    public Task<Result> HandleAsync(PostExpenseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.PostAsync<Expense>(db, branches, numbers, clock, audit, request.Id, DocumentType.Expense, cancellationToken);
    }
}

[RequiresPermission(Permissions.Expenses.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class VoidExpenseHandler(IAppDbContext db, IBranchAccess branches, ITenantContext tenant, IClock clock, IAuditWriter audit) : IHandler<VoidExpenseCommand, Result>
{
    public Task<Result> HandleAsync(VoidExpenseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.VoidAsync<Expense>(db, branches, tenant, clock, audit, request.Id, request.Reason, cancellationToken);
    }
}

[RequiresPermission(Permissions.Expenses.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class DeleteExpenseHandler(IAppDbContext db, IBranchAccess branches, IAuditWriter audit) : IHandler<DeleteExpenseCommand, Result>
{
    public Task<Result> HandleAsync(DeleteExpenseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.DeleteAsync<Expense>(db, branches, audit, request.Id, cancellationToken);
    }
}

[RequiresPermission(Permissions.Expenses.View)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class ListExpensesHandler(IAppDbContext db) : IHandler<ListExpensesQuery, Result<IReadOnlyList<CashDocumentView>>>
{
    public Task<Result<IReadOnlyList<CashDocumentView>>> HandleAsync(ListExpensesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.ListAsync<Expense, ExpenseCategory>(db, request.Status, d => d.SupplierId, () => ExpensePartyNames(db, cancellationToken), cancellationToken, request.Page);
    }

    internal static Task<Dictionary<Guid, string>> ExpensePartyNames(IAppDbContext db, CancellationToken cancellationToken) =>
        db.Set<Supplier>().AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
}

[RequiresPermission(Permissions.Expenses.View)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class GetExpenseHandler(IAppDbContext db) : IHandler<GetExpenseQuery, Result<CashDocumentView>>
{
    public Task<Result<CashDocumentView>> HandleAsync(GetExpenseQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.GetAsync<Expense, ExpenseCategory>(db, request.Id, d => d.SupplierId, () => ListExpensesHandler.ExpensePartyNames(db, cancellationToken), cancellationToken);
    }
}

// ---- Income handlers ----------------------------------------------------------------------------------------------

[RequiresPermission(Permissions.Income.View)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class ListIncomeCategoriesHandler(IAppDbContext db) : IHandler<ListIncomeCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>>
{
    public Task<Result<IReadOnlyList<CashCategoryView>>> HandleAsync(ListIncomeCategoriesQuery request, CancellationToken cancellationToken = default) =>
        CashDocumentSupport.ListCategoriesAsync<IncomeCategory>(db, cancellationToken);
}

[RequiresPermission(Permissions.Income.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class CreateIncomeCategoryHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateIncomeCategoryCommand, Result<Guid>>
{
    public Task<Result<Guid>> HandleAsync(CreateIncomeCategoryCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.CreateCategoryAsync(db, audit, IncomeCategory.Create(request.Code, request.Name, request.NameAr), request.Code, cancellationToken);
    }
}

[RequiresPermission(Permissions.Income.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class SetIncomeCategoryStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetIncomeCategoryStatusCommand, Result>
{
    public Task<Result> HandleAsync(SetIncomeCategoryStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.SetCategoryStatusAsync<IncomeCategory>(db, audit, request.Id, request.Active, cancellationToken);
    }
}

[RequiresPermission(Permissions.Income.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class CreateIncomeHandler(IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, ITaxRateResolver taxRates, IAuditWriter audit)
    : IHandler<CreateIncomeCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateIncomeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CustomerId is { } customerId && !await db.Set<Customer>().AnyAsync(c => c.Id == customerId, cancellationToken))
        {
            return Error.NotFound("MST-1", "Errors.Customers.NotFound");
        }

        return await CashDocumentSupport.CreateAsync<Income, IncomeCategory>(
            db, clock, tenant, branches, taxRates, audit,
            new NewCashDocument(request.BranchId, request.CategoryId, request.FinancialAccountId, request.Date, request.Amount, request.TaxId, request.Description),
            (date, today, tax) => Income.Create(request.BranchId, request.CategoryId, request.CustomerId, request.FinancialAccountId, date, today, request.Description, tax),
            cancellationToken);
    }
}

[RequiresPermission(Permissions.Income.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class PostIncomeHandler(IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, IClock clock, IAuditWriter audit) : IHandler<PostIncomeCommand, Result>
{
    public Task<Result> HandleAsync(PostIncomeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.PostAsync<Income>(db, branches, numbers, clock, audit, request.Id, DocumentType.Income, cancellationToken);
    }
}

[RequiresPermission(Permissions.Income.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class VoidIncomeHandler(IAppDbContext db, IBranchAccess branches, ITenantContext tenant, IClock clock, IAuditWriter audit) : IHandler<VoidIncomeCommand, Result>
{
    public Task<Result> HandleAsync(VoidIncomeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.VoidAsync<Income>(db, branches, tenant, clock, audit, request.Id, request.Reason, cancellationToken);
    }
}

[RequiresPermission(Permissions.Income.Manage)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class DeleteIncomeHandler(IAppDbContext db, IBranchAccess branches, IAuditWriter audit) : IHandler<DeleteIncomeCommand, Result>
{
    public Task<Result> HandleAsync(DeleteIncomeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.DeleteAsync<Income>(db, branches, audit, request.Id, cancellationToken);
    }
}

[RequiresPermission(Permissions.Income.View)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class ListIncomeHandler(IAppDbContext db) : IHandler<ListIncomeQuery, Result<IReadOnlyList<CashDocumentView>>>
{
    public Task<Result<IReadOnlyList<CashDocumentView>>> HandleAsync(ListIncomeQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.ListAsync<Income, IncomeCategory>(db, request.Status, d => d.CustomerId, () => IncomePartyNames(db, cancellationToken), cancellationToken, request.Page);
    }

    internal static Task<Dictionary<Guid, string>> IncomePartyNames(IAppDbContext db, CancellationToken cancellationToken) =>
        db.Set<Customer>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
}

[RequiresPermission(Permissions.Income.View)]
[RequiresModule(ModuleCodes.Expenses)]
public sealed class GetIncomeHandler(IAppDbContext db) : IHandler<GetIncomeQuery, Result<CashDocumentView>>
{
    public Task<Result<CashDocumentView>> HandleAsync(GetIncomeQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CashDocumentSupport.GetAsync<Income, IncomeCategory>(db, request.Id, d => d.CustomerId, () => ListIncomeHandler.IncomePartyNames(db, cancellationToken), cancellationToken);
    }
}
