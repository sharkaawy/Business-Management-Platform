using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Invitations;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Invitations;

public sealed class AcceptModel(IHandler<AcceptInvitationCommand, Result<AcceptedInvitation>> accept, IAccountService account) : PageModel
{
    public string? Token { get; private set; }

    public string? Error { get; private set; }

    public void OnGet(string? token) => Token = token;

    public async Task<IActionResult> OnPostAsync(string? token)
    {
        Token = token;
        var result = await accept.HandleAsync(new AcceptInvitationCommand(token ?? string.Empty), HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            Error = result.Error.Message;
            return Page();
        }

        await account.SwitchActivityAsync(result.Value.ActivityId, HttpContext.RequestAborted);
        return RedirectToPage("/Activities/Index");
    }
}