using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Payments;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListPaymentsQuery, Result<IReadOnlyList<PaymentSummary>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>> listCustomers,
    IHandler<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>> listSuppliers,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> listAccounts,
    IHandler<ReceivePaymentCommand, Result<Guid>> receive,
    IHandler<DisbursePaymentCommand, Result<Guid>> disburse) : BmpPageModel(permissions)
{
    public IReadOnlyList<PaymentSummary> Items { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public IReadOnlyList<CustomerView> Customers { get; private set; } = [];

    public IReadOnlyList<SupplierView> Suppliers { get; private set; } = [];

    public IReadOnlyList<FinancialAccountSummary> Accounts { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public bool OnlyUnallocated { get; set; }

    [BindProperty]
    public PaymentType PaymentType { get; set; }

    [BindProperty]
    public Guid? CustomerId { get; set; }

    [BindProperty]
    public Guid? SupplierId { get; set; }

    [BindProperty]
    public Guid BranchId { get; set; }

    [BindProperty]
    public Guid FinancialAccountId { get; set; }

    [BindProperty]
    public PaymentMethodKind Method { get; set; }

    [BindProperty]
    public decimal Amount { get; set; }

    [BindProperty]
    public DateOnly? PaymentDate { get; set; }

    [BindProperty]
    public string? Reference { get; set; }

    [BindProperty]
    public string? ChequeNumber { get; set; }

    [BindProperty]
    public DateOnly? ChequeDueDate { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var result = PaymentType == PaymentType.Receipt
            ? await receive.HandleAsync(new ReceivePaymentCommand(CustomerId ?? Guid.Empty, BranchId, FinancialAccountId, Method, Amount, PaymentDate, Reference, ChequeNumber, ChequeDueDate, Notes, null), Ct)
            : await disburse.HandleAsync(new DisbursePaymentCommand(SupplierId ?? Guid.Empty, BranchId, FinancialAccountId, Method, Amount, PaymentDate, Reference, ChequeNumber, ChequeDueDate, Notes, null), Ct);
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
        var items = await list.HandleAsync(new ListPaymentsQuery(OnlyUnallocated: OnlyUnallocated), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? branches.Value : [];
        var customers = await listCustomers.HandleAsync(new ListCustomersQuery(), Ct);
        Customers = customers.IsSuccess ? customers.Value : [];
        var suppliers = await listSuppliers.HandleAsync(new ListSuppliersQuery(), Ct);
        Suppliers = suppliers.IsSuccess ? suppliers.Value : [];
        var accounts = await listAccounts.HandleAsync(new ListFinancialAccountsQuery(ActiveOnly: true), Ct);
        Accounts = accounts.IsSuccess ? accounts.Value : [];
    }
}
