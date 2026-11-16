using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Accounts;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<CreateFinancialAccountCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<FinancialAccountSummary> Items { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    [BindProperty]
    public FinancialAccountType AccountType { get; set; }

    [BindProperty]
    public Guid? BranchId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

    [BindProperty]
    public string? BankName { get; set; }

    [BindProperty]
    public string? AccountNumber { get; set; }

    [BindProperty]
    public string? Iban { get; set; }

    [BindProperty]
    public decimal OpeningBalance { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var result = await create.HandleAsync(
            new CreateFinancialAccountCommand(AccountType, BranchId, Code ?? string.Empty, Name ?? string.Empty, NameAr, BankName, AccountNumber, Iban, OpeningBalance), Ct);
        Show(result, "Account created.");
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListFinancialAccountsQuery(), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? branches.Value : [];
    }
}
