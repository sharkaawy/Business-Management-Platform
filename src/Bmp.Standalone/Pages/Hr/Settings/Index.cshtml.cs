using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Settings;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<GetHrSettingsQuery, Result<HrSettingsView>> get,
    IHandler<UpdateHrSettingsCommand, Result> update) : BmpPageModel(permissions)
{
    public HrSettingsView? Current { get; private set; }

    public bool CanManage => Can(Permissions.Payroll.Manage);

    [BindProperty]
    public List<int> Weekend { get; set; } = [];

    [BindProperty]
    public TimeOnly ShiftStart { get; set; }

    [BindProperty]
    public decimal ShiftHours { get; set; }

    [BindProperty]
    public int LateGraceMinutes { get; set; }

    [BindProperty]
    public decimal OvertimeRate { get; set; }

    [BindProperty]
    public int DaysPerMonth { get; set; }

    [BindProperty]
    public decimal EmployeeSocialRate { get; set; }

    [BindProperty]
    public decimal EmployerSocialRate { get; set; }

    [BindProperty]
    public decimal SocialInsuranceCap { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var mask = Weekend.Where(d => d is >= 0 and <= 6).Aggregate(0, (m, d) => m | (1 << d));
        var settings = new HrSettingsView(mask, ShiftStart, ShiftHours, LateGraceMinutes, OvertimeRate, DaysPerMonth, EmployeeSocialRate, EmployerSocialRate, SocialInsuranceCap);
        Show(await update.HandleAsync(new UpdateHrSettingsCommand(settings), Ct), "Settings saved.");
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetHrSettingsQuery(), Ct);
        Current = result.IsSuccess ? result.Value : null;
    }
}
