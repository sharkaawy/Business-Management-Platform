using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Gateways;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<GetGatewaySettingsQuery, Result<GatewaySettingsView>> get,
    IHandler<SaveGatewaySettingsCommand, Result> save,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> listAccounts) : BmpPageModel(permissions)
{
    public const string GatewayCode = PaymentGateway.ThawaniCode;

    public GatewaySettingsView? Settings { get; private set; }

    /// <summary>This site's own host, offered as the value to start with.</summary>
    public string? SiteHost => Request.Host.Host;

    public IReadOnlyList<FinancialAccountSummary> Accounts { get; private set; } = [];

    [BindProperty]
    public GatewayMode Mode { get; set; }

    [BindProperty]
    public string? PublishableKey { get; set; }

    /// <summary>Write-only: never filled in from the stored value (OPY-1).</summary>
    [BindProperty]
    public string? SecretKey { get; set; }

    /// <summary>Write-only: never filled in from the stored value (OPY-1).</summary>
    [BindProperty]
    public string? WebhookSecret { get; set; }

    [BindProperty]
    public Guid FinancialAccountId { get; set; }

    [BindProperty]
    public bool Active { get; set; }

    /// <summary>B-35: host names the customer may return to after paying.</summary>
    [BindProperty]
    public string? ReturnHosts { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAsync();
        if (Settings is { Configured: true })
        {
            Mode = Settings.Mode;
            PublishableKey = Settings.PublishableKey;
            FinancialAccountId = Settings.FinancialAccountId ?? Guid.Empty;
            Active = Settings.Active;
            ReturnHosts = Settings.ReturnHosts.Replace(",", ", ", StringComparison.Ordinal);
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var result = await save.HandleAsync(new SaveGatewaySettingsCommand(GatewayCode, Mode, PublishableKey, SecretKey, WebhookSecret, FinancialAccountId, Active, ReturnHosts ?? string.Empty), Ct);
        Show(result, "Settings saved.");
        SecretKey = null;
        WebhookSecret = null;
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var settings = await get.HandleAsync(new GetGatewaySettingsQuery(GatewayCode), Ct);
        Settings = settings.IsSuccess ? settings.Value : null;
        var accounts = await listAccounts.HandleAsync(new ListFinancialAccountsQuery(ActiveOnly: true), Ct);
        Accounts = accounts.IsSuccess ? accounts.Value : [];
    }
}
