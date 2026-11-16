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

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostSwitchAsync(Guid id)
    {
        var result = await account.SwitchActivityAsync(id, HttpContext.RequestAborted);
        if (result.IsSuccess)
        {
            return RedirectToPage();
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