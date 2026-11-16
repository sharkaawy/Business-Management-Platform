using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages;

/// <summary>
/// What every back-office page needs: the member's permissions (to show only the buttons they may press; the handlers
/// check again, ROL-6) and one way to turn a <see cref="Result"/> into the message the page shows.
/// </summary>
public abstract class BmpPageModel(IPermissionService permissions) : PageModel
{
    private MemberAccess? _access;

    public string? Message { get; protected set; }

    public bool Failed { get; protected set; }

    public List<string> Details { get; } = [];

    /// <summary>True when the signed-in member holds the permission in the current Activity.</summary>
    public bool Can(string permission) => _access?.Has(permission) == true;

    protected async Task LoadAccessAsync() => _access = await permissions.GetAccessAsync(HttpContext.RequestAborted);

    protected CancellationToken Ct => HttpContext.RequestAborted;

    /// <summary>Shows the outcome of an action. Returns true when it succeeded, so the caller can carry on (redirect, reload).</summary>
    protected bool Show(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        return result.IsSuccess;
    }

    protected bool Show<T>(Result<T> result, string success) => Show(result.IsFailure ? result.Error : Result.Success(), success);
}
