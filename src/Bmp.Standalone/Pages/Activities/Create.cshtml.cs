using System.ComponentModel.DataAnnotations;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Domain.Common;
using Bmp.Standalone;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Activities;

public sealed class CreateModel(IHandler<RegisterActivityCommand, Result<Guid>> register, IAccountService account, ActivityAutoSetup autoSetup) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? Error { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await register.HandleAsync(
            new RegisterActivityCommand(Input.Name, Input.NameAr, Input.RegistrationNumber, Input.TaxNumber, Input.CountryCode),
            HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            Error = result.Error.Message;
            return Page();
        }

        if (autoSetup.Enabled)
        {
            var approved = await autoSetup.ApproveAsync(result.Value, HttpContext.RequestAborted);
            if (approved.IsFailure)
            {
                Error = approved.Error.Message;
                return Page();
            }
        }

        await account.SwitchActivityAsync(result.Value, HttpContext.RequestAborted);
        return RedirectToPage("Index", new { choose = true });
    }

    public sealed class InputModel
    {
        [Required, Display(Name = "Name")]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Name (Arabic)")]
        public string? NameAr { get; set; }

        [Required, Display(Name = "Registration number")]
        public string RegistrationNumber { get; set; } = string.Empty;

        [Display(Name = "Tax number")]
        public string? TaxNumber { get; set; }

        [Required, Display(Name = "Country")]
        public string CountryCode { get; set; } = "OM";
    }
}