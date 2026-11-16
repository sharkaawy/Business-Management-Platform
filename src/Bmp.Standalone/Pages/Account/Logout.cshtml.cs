using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Account;

public sealed class LogoutModel(IAccountService account) : PageModel
{
    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await account.SignOutAsync();
        return RedirectToPage("/Index");
    }
}