using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Employees;

public sealed class ExpiringModel(
    IPermissionService permissions,
    IHandler<ListEmployeeDocumentsQuery, Result<IReadOnlyList<EmployeeDocumentView>>> list) : BmpPageModel(permissions)
{
    public static readonly int[] Windows = [30, 60, 90, 180];

    public IReadOnlyList<EmployeeDocumentView> Documents { get; private set; } = [];

    /// <summary>Documents that expire within this many days (those already expired are always listed).</summary>
    [BindProperty(SupportsGet = true)]
    public int Days { get; set; } = 60;

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        if (!Windows.Contains(Days))
        {
            Days = 60;
        }

        var result = await list.HandleAsync(new ListEmployeeDocumentsQuery(ExpiringWithinDays: Days), Ct);
        if (Show(result, string.Empty))
        {
            Message = null;
            Documents = result.Value;
        }
    }
}
