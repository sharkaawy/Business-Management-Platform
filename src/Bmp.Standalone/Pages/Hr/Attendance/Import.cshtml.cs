using System.Text;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Attendance;

public sealed class ImportModel(
    IPermissionService permissions,
    IHandler<ImportAttendanceCommand, Result<AttendanceImportResult>> import) : BmpPageModel(permissions)
{
    private const long MaxBytes = 2 * 1024 * 1024;

    public AttendanceImportResult? Outcome { get; private set; }

    /// <summary>The file picked on the page; the text box is for pasting the same lines.</summary>
    [BindProperty]
    public IFormFile? Upload { get; set; }

    [BindProperty]
    public string? Csv { get; set; }

    public Task OnGetAsync() => LoadAccessAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var text = Csv;
        if (Upload is { Length: > 0 } file)
        {
            if (file.Length > MaxBytes)
            {
                Message = "The file is too large (2 MB at most).";
                Failed = true;
                return Page();
            }

            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            text = await reader.ReadToEndAsync(Ct);
        }

        var result = await import.HandleAsync(new ImportAttendanceCommand(text ?? string.Empty), Ct);
        if (Show(result, string.Empty))
        {
            Outcome = result.Value;
            Failed = result.Value.Issues.Count > 0;
            Message = Failed ? "Nothing was saved. Fix the lines below and send the file again." : "Attendance imported.";
        }

        return Page();
    }
}
