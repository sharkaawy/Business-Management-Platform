using Bmp.Application.Abstractions;
using Bmp.Application.Authorization;
using Bmp.Standalone;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Settings;

/// <summary>Fills the business the person is working in with sample records for every service (see <see cref="SampleDataBuilder"/>).</summary>
public sealed class SampleDataModel(IPermissionService permissions, ActivityAutoSetup setup, SampleDataBuilder builder, ILogger<SampleDataModel> logger) : PageModel
{
    public bool Allowed { get; private set; }

    public bool CanManage { get; private set; }

    public bool AlreadyLoaded { get; private set; }

    public string? Error { get; private set; }

    public SampleDataReport? Report { get; private set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync();
        if (!Allowed || !CanManage || AlreadyLoaded)
        {
            return Page();
        }

        try
        {
            Report = await builder.BuildAsync(HttpContext.RequestAborted);
            AlreadyLoaded = true;
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError(ex, "The sample data could not be completed.");
            Error = ex.Message;
        }

        return Page();
    }

    private async Task LoadAsync()
    {
        Allowed = setup.SampleDataAllowed;
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Settings.Manage) == true;
        AlreadyLoaded = Allowed && CanManage && await builder.AlreadyLoadedAsync(HttpContext.RequestAborted);
    }
}
