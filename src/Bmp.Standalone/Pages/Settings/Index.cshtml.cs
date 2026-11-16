using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Settings;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<GetActivitySettingsQuery, Result<ActivitySettingsView>> get,
    IHandler<UpdateActivitySettingsCommand, Result> update) : PageModel
{
    public ActivitySettingsView? Current { get; private set; }

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostAsync(
        bool pricesIncludeTax, bool allowNegativeStock, bool allowSelfApproval, StockCountMode stockCountMode, int? returnWindowDays,
        int defaultPaymentTermDays, string? invoiceFooterText, string? invoiceFooterTextAr)
    {
        var values = new ActivitySettingsValues(
            pricesIncludeTax, allowNegativeStock, allowSelfApproval, stockCountMode, returnWindowDays, defaultPaymentTermDays,
            invoiceFooterText, invoiceFooterTextAr);
        var result = await update.HandleAsync(new UpdateActivitySettingsCommand(values), HttpContext.RequestAborted);
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : "Settings saved.";
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Settings.Manage) == true;
        var settings = await get.HandleAsync(new GetActivitySettingsQuery(), HttpContext.RequestAborted);
        Current = settings.IsSuccess ? settings.Value : null;
    }
}
