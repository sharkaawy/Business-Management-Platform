using System.Security.Claims;
using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Activities;

public sealed class IndexModel(IAccountService account) : PageModel
{
    public IReadOnlyList<UserActivity> Activities { get; private set; } = [];

    public Guid? CurrentActivityId { get; private set; }

    public string? Error { get; private set; }

    /// <summary>
    /// Fewer steps: a member who is already inside an Activity goes straight to the dashboard, and a member of exactly one Activity is taken
    /// into it at once. The list is for choosing, so the "switch Activity" links ask for it (<c>?choose=true</c>).
    /// </summary>
    public async Task<IActionResult> OnGetAsync(bool choose = false)
    {
        await LoadAsync();
        if (!choose && CurrentActivityId is not null)
        {
            return RedirectToPage("/Index");
        }

        if (!choose && Activities.Count == 1 && Activities[0].CanEnter)
        {
            var result = await account.SwitchActivityAsync(Activities[0].ActivityId, HttpContext.RequestAborted);
            if (result.IsSuccess)
            {
                return RedirectToPage("/Index");
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSwitchAsync(Guid id)
    {
        var result = await account.SwitchActivityAsync(id, HttpContext.RequestAborted);
        if (result.IsSuccess)
        {
            return RedirectToPage("/Index");
        }

        Error = result.Error.Message;
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        Activities = await account.MyActivitiesAsync(HttpContext.RequestAborted);
        CurrentActivityId = Guid.TryParse(User.FindFirstValue(BmpClaims.ActivityId), out var id) ? id : null;
    }
}