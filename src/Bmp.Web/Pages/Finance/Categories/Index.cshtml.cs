using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Categories;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListExpenseCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>> listExpense,
    IHandler<CreateExpenseCategoryCommand, Result<Guid>> createExpense,
    IHandler<SetExpenseCategoryStatusCommand, Result> statusExpense,
    IHandler<ListIncomeCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>> listIncome,
    IHandler<CreateIncomeCategoryCommand, Result<Guid>> createIncome,
    IHandler<SetIncomeCategoryStatusCommand, Result> statusIncome) : BmpPageModel(permissions)
{
    public IReadOnlyList<CashCategoryView> Items { get; private set; } = [];

    /// <summary>"expense" or "income".</summary>
    [BindProperty(SupportsGet = true)]
    public string Kind { get; set; } = "expense";

    public bool IsIncome => string.Equals(Kind, "income", StringComparison.OrdinalIgnoreCase);

    public bool CanManage => Can(IsIncome ? Permissions.Income.Manage : Permissions.Expenses.Manage);

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var result = IsIncome
            ? await createIncome.HandleAsync(new CreateIncomeCategoryCommand(Code ?? string.Empty, Name ?? string.Empty, NameAr), Ct)
            : await createExpense.HandleAsync(new CreateExpenseCategoryCommand(Code ?? string.Empty, Name ?? string.Empty, NameAr), Ct);
        Show(result, "Category created.");
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active)
    {
        await LoadAccessAsync();
        var result = IsIncome
            ? await statusIncome.HandleAsync(new SetIncomeCategoryStatusCommand(id, active), Ct)
            : await statusExpense.HandleAsync(new SetExpenseCategoryStatusCommand(id, active), Ct);
        Show(result, "Category updated.");
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = IsIncome ? await listIncome.HandleAsync(new ListIncomeCategoriesQuery(), Ct) : await listExpense.HandleAsync(new ListExpenseCategoriesQuery(), Ct);
        Items = items.IsSuccess ? items.Value : [];
    }
}
