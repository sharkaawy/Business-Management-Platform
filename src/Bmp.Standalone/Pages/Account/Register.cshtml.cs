using System.ComponentModel.DataAnnotations;
using Bmp.Application.Abstractions;
using Bmp.Standalone;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Account;

public sealed class RegisterModel(IAccountService account, ActivityAutoSetup autoSetup) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<string> Errors { get; } = [];

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var registered = await account.RegisterAsync(new RegisterAccountRequest(Input.Email, Input.Password, Input.FullName), HttpContext.RequestAborted);
        if (registered.IsFailure)
        {
            Errors.Add(registered.Error.Message);
            Errors.AddRange(registered.Error.Details?.SelectMany(d => d.Value) ?? []);
            return Page();
        }

        if (autoSetup.Enabled)
        {
            // A ready Activity to edit instead of an empty page; sign-in then enters it.
            var created = await autoSetup.CreateDefaultAsync(registered.Value, Input.FullName, HttpContext.RequestAborted);
            if (created.IsFailure)
            {
                Errors.Add(created.Error.Message);
                return Page();
            }
        }

        var signedIn = await account.SignInAsync(Input.Email, Input.Password, rememberMe: false, HttpContext.RequestAborted);
        return signedIn.IsSuccess ? RedirectToPage("/Activities/Index") : RedirectToPage("Login");
    }

    public sealed class InputModel
    {
        [Required, Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress, Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required, DataType(DataType.Password), Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;
    }
}