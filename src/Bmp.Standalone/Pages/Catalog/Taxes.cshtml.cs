using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Catalog;

public sealed class TaxesModel(
    IPermissionService permissions,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> list,
    IHandler<CreateTaxCommand, Result<Guid>> create,
    IHandler<AddTaxRateCommand, Result> addRate,
    IHandler<SetTaxStatusCommand, Result> setStatus,
    IHandler<ListExemptionReasonsQuery, Result<IReadOnlyList<ExemptionReasonView>>> listReasons,
    IHandler<CreateExemptionReasonCommand, Result<Guid>> createReason,
    IHandler<SetExemptionReasonStatusCommand, Result> setReasonStatus) : PageModel
{
    public IReadOnlyList<TaxView> Taxes { get; private set; } = [];

    public IReadOnlyList<ExemptionReasonView> Reasons { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync(string? code, string? name, string? nameAr, TaxType taxType, decimal rate, DateOnly effectiveFrom) =>
        await Done(await create.HandleAsync(new CreateTaxCommand(code ?? string.Empty, name ?? string.Empty, nameAr, taxType, rate, effectiveFrom), HttpContext.RequestAborted), "Tax created.");

    public async Task<IActionResult> OnPostAddRateAsync(Guid taxId, decimal rate, DateOnly effectiveFrom) =>
        await Done(await addRate.HandleAsync(new AddTaxRateCommand(taxId, rate, effectiveFrom), HttpContext.RequestAborted), "Rate added.");

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active) =>
        await Done(await setStatus.HandleAsync(new SetTaxStatusCommand(id, active), HttpContext.RequestAborted), "Tax updated.");

    public async Task<IActionResult> OnPostCreateReasonAsync(string? code, string? text, string? textAr) =>
        await Done(await createReason.HandleAsync(new CreateExemptionReasonCommand(code ?? string.Empty, text ?? string.Empty, textAr), HttpContext.RequestAborted), "Reason created.");

    public async Task<IActionResult> OnPostReasonStatusAsync(Guid id, bool active) =>
        await Done(await setReasonStatus.HandleAsync(new SetExemptionReasonStatusCommand(id, active), HttpContext.RequestAborted), "Reason updated.");

    private async Task<IActionResult> Done(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Taxes.Manage) == true;
        var taxes = await list.HandleAsync(new ListTaxesQuery(), HttpContext.RequestAborted);
        Taxes = taxes.IsSuccess ? taxes.Value : [];
        var reasons = await listReasons.HandleAsync(new ListExemptionReasonsQuery(), HttpContext.RequestAborted);
        Reasons = reasons.IsSuccess ? reasons.Value : [];
    }
}
