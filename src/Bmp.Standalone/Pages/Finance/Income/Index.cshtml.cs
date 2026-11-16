using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Income;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListIncomeQuery, Result<IReadOnlyList<CashDocumentView>>> list,
    IHandler<ListIncomeCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>> listCategories,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>> listCustomers,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> listAccounts,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<CreateIncomeCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<CashDocumentView> Items { get; private set; } = [];

    public IReadOnlyList<CashCategoryView> Categories { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public IReadOnlyList<CustomerView> Customers { get; private set; } = [];

    public IReadOnlyList<FinancialAccountSummary> Accounts { get; private set; } = [];

    public IReadOnlyList<TaxView> Taxes { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public CashDocumentStatus? Status { get; set; }

    [BindProperty]
    public Guid BranchId { get; set; }

    [BindProperty]
    public Guid CategoryId { get; set; }

    [BindProperty]
    public Guid? CustomerId { get; set; }

    [BindProperty]
    public Guid FinancialAccountId { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public decimal Amount { get; set; }

    [BindProperty]
    public Guid? TaxId { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var result = await create.HandleAsync(new CreateIncomeCommand(BranchId, CategoryId, CustomerId, FinancialAccountId, Date, Amount, TaxId, Description), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Details", new { id = result.Value });
        }

        Show(result, string.Empty);
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListIncomeQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var categories = await listCategories.HandleAsync(new ListIncomeCategoriesQuery(), Ct);
        Categories = categories.IsSuccess ? [.. categories.Value.Where(c => c.IsActive)] : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? branches.Value : [];
        var suppliers = await listCustomers.HandleAsync(new ListCustomersQuery(), Ct);
        Customers = suppliers.IsSuccess ? suppliers.Value : [];
        var accounts = await listAccounts.HandleAsync(new ListFinancialAccountsQuery(ActiveOnly: true), Ct);
        Accounts = accounts.IsSuccess ? accounts.Value : [];
        var taxes = await listTaxes.HandleAsync(new ListTaxesQuery(), Ct);
        Taxes = taxes.IsSuccess ? [.. taxes.Value.Where(t => t.Status == RecordStatus.Active)] : [];
    }
}
