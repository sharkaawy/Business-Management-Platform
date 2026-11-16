using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Admin;
using Bmp.Application.Authorization;
using Bmp.Application.Modules;
using Bmp.Application.Subscriptions;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Admin;

public sealed class ActivityModel(
    IHandler<GetActivityAdminQuery, Result<ActivityAdminView>> get,
    IHandler<ListPlansQuery, Result<IReadOnlyList<PlanSummary>>> listPlans,
    IHandler<ApproveActivityCommand, Result> approve,
    IHandler<RejectActivityCommand, Result> reject,
    IHandler<SuspendActivityCommand, Result> suspend,
    IHandler<ReactivateActivityCommand, Result> reactivate,
    IHandler<CancelActivityCommand, Result> cancel,
    IHandler<EnableModuleCommand, Result> enableModule,
    IHandler<DisableModuleCommand, Result> disableModule,
    IHandler<RenewSubscriptionCommand, Result> renew,
    IHandler<ChangePlanCommand, Result> changePlan,
    IHandler<ExtendSubscriptionCommand, Result> extend,
    IHandler<SetLimitOverrideCommand, Result> setLimit,
    IHandler<RemoveLimitOverrideCommand, Result> removeLimit,
    IClock clock) : PageModel
{
    public ActivityAdminView? View { get; private set; }

    public IReadOnlyList<PlanSummary> Plans { get; private set; } = [];

    /// <summary>Core modules are always on and are not offered for enabling or disabling.</summary>
    public IReadOnlySet<string> CoreModules { get; } = ModuleCodes.All.Where(m => m.IsCore).Select(m => m.Code).ToHashSet();

    public DateTime NowUtc => clock.UtcNow.UtcDateTime;

    public string? LoadError { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync(Guid id)
    {
        ReadOutcome();
        return LoadAsync(id);
    }

    public Task<IActionResult> OnPostApproveAsync(Guid id) => Run(id, ct => approve.HandleAsync(new ApproveActivityCommand(id), ct), "Approved. The trial has started.");

    public Task<IActionResult> OnPostRejectAsync(Guid id, string? reason) => Run(id, ct => reject.HandleAsync(new RejectActivityCommand(id, reason), ct), "Rejected.");

    public Task<IActionResult> OnPostSuspendAsync(Guid id, string? reason) => Run(id, ct => suspend.HandleAsync(new SuspendActivityCommand(id, reason), ct), "Suspended.");

    public Task<IActionResult> OnPostReactivateAsync(Guid id) => Run(id, ct => reactivate.HandleAsync(new ReactivateActivityCommand(id), ct), "Reactivated.");

    public Task<IActionResult> OnPostCancelAsync(Guid id, string? reason) => Run(id, ct => cancel.HandleAsync(new CancelActivityCommand(id, reason), ct), "Cancelled. The export window is open.");

    public Task<IActionResult> OnPostRenewAsync(Guid id) => Run(id, ct => renew.HandleAsync(new RenewSubscriptionCommand(id), ct), "Renewal recorded.");

    public Task<IActionResult> OnPostChangePlanAsync(Guid id, string planCode, bool immediate) =>
        Run(id, ct => changePlan.HandleAsync(new ChangePlanCommand(id, planCode, immediate), ct), immediate ? "Plan changed." : "Downgrade scheduled for the end of the cycle.");

    public Task<IActionResult> OnPostExtendAsync(Guid id, int days, string? reason) =>
        Run(id, ct => extend.HandleAsync(new ExtendSubscriptionCommand(id, days, reason), ct), $"Extended by {days} days.");

    public Task<IActionResult> OnPostLimitAsync(Guid id, string limitKey, string? value, string? reason, string action)
    {
        if (action == "remove")
        {
            return Run(id, ct => removeLimit.HandleAsync(new RemoveLimitOverrideCommand(id, limitKey), ct), $"{limitKey} override removed.");
        }

        long? parsed = string.IsNullOrWhiteSpace(value) ? null : long.TryParse(value, out var number) ? number : -2;
        return Run(id, ct => setLimit.HandleAsync(new SetLimitOverrideCommand(id, limitKey, parsed, reason, null), ct), $"{limitKey} override set.");
    }

    public IEnumerable<string> LimitKeys => Bmp.Application.Authorization.LimitKeys.All.Select(l => l.Key);

    public Task<IActionResult> OnPostModuleAsync(Guid id, string module, string? reason, bool includeDependencies, string action) =>
        action == "disable"
            ? Run(id, ct => disableModule.HandleAsync(new DisableModuleCommand(id, module, reason), ct), $"{module} disabled.")
            : Run(id, ct => enableModule.HandleAsync(new EnableModuleCommand(id, module, reason, includeDependencies), ct), $"{module} enabled.");

    /// <summary>
    /// A browser navigation gets post-redirect-get, so the address bar never keeps <c>?handler=…</c> and a refresh never
    /// repeats an action. A modal form (posted by site.js with fetch) gets the page back, so a failure stays in the dialog.
    /// </summary>
    private async Task<IActionResult> Run(Guid id, Func<CancellationToken, Task<Result>> action, string success)
    {
        var result = await action(HttpContext.RequestAborted);
        var message = result.IsFailure ? result.Error.Message : success;
        List<string> details = result.IsFailure ? [.. result.Error.Details?.SelectMany(d => d.Value) ?? []] : [];

        var mode = Request.Headers["Sec-Fetch-Mode"].ToString();
        if (mode.Length == 0 || mode == "navigate")
        {
            TempData[nameof(Message)] = message;
            TempData[nameof(Failed)] = result.IsFailure;
            TempData[nameof(Details)] = string.Join('\n', details);
            return RedirectToPage(new { id });
        }

        Failed = result.IsFailure;
        Message = message;
        Details.AddRange(details);
        await LoadAsync(id);
        return Page();
    }

    private void ReadOutcome()
    {
        if (TempData[nameof(Message)] is string message)
        {
            Message = message;
            Failed = TempData[nameof(Failed)] is true;
            if (TempData[nameof(Details)] is string details && details.Length > 0)
            {
                Details.AddRange(details.Split('\n'));
            }
        }
    }

    private async Task LoadAsync(Guid id)
    {
        var view = await get.HandleAsync(new GetActivityAdminQuery(id), HttpContext.RequestAborted);
        View = view.IsSuccess ? view.Value : null;
        LoadError = view.IsFailure ? $"{view.Error.Code}: {view.Error.Message}" : null;
        var plans = await listPlans.HandleAsync(new ListPlansQuery(), HttpContext.RequestAborted);
        Plans = plans.IsSuccess ? plans.Value : [];
    }
}