using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Admin;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Admin;

/// <summary>Platform admin only (the folder's policy and the handlers both check). A backup holds every company's data, so it is never offered to a company's own members.</summary>
[RequestSizeLimit(1_073_741_824)] // 1 GB, as web.config allows for this page
[RequestFormLimits(MultipartBodyLengthLimit = 1_073_741_824)]
public sealed class BackupsModel(
    IHandler<ListBackupsQuery, Result<IReadOnlyList<BackupInfo>>> list,
    IHandler<CreateBackupCommand, Result<BackupInfo>> create,
    IHandler<DeleteBackupCommand, Result> delete,
    IHandler<GetBackupQuery, Result<BackupDownload>> get,
    IHandler<RestoreBackupCommand, Result<RestoreOutcome>> restore) : PageModel
{
    public IReadOnlyList<BackupInfo> Backups { get; private set; } = [];

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public RestoreOutcome? Restored { get; private set; }

    /// <summary>The box the person ticks to say they know a restore replaces everything.</summary>
    [BindProperty]
    public bool Confirm { get; set; }

    [BindProperty]
    public IFormFile? Upload { get; set; }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024):N0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1048576.0:N1} MB",
        _ => $"{bytes / 1073741824.0:N2} GB",
    };

    private CancellationToken Ct => HttpContext.RequestAborted;

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var result = await create.HandleAsync(new CreateBackupCommand(), Ct);
        Report(result.IsFailure ? result.Error : Result.Success(), "Backup created.");
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnGetDownloadAsync(string name)
    {
        var result = await get.HandleAsync(new GetBackupQuery(name), Ct);
        if (result.IsFailure)
        {
            Report(result.Error, string.Empty);
            await LoadAsync();
            return Page();
        }

        return File(result.Value.Content, "application/zip", result.Value.Name);
    }

    public async Task<IActionResult> OnPostDeleteAsync(string name)
    {
        Report(await delete.HandleAsync(new DeleteBackupCommand(name), Ct), "Backup deleted.");
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostRestoreAsync(string name)
    {
        if (!Confirm)
        {
            Report(Error.Validation("BKP-4", "Errors.Backup.NotConfirmed"), string.Empty);
        }
        else
        {
            await RestoreAsync(new RestoreBackupCommand(null, name));
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostRestoreUploadAsync()
    {
        if (!Confirm)
        {
            Report(Error.Validation("BKP-4", "Errors.Backup.NotConfirmed"), string.Empty);
        }
        else if (Upload is not { Length: > 0 } file)
        {
            Report(Error.Validation("BKP-2", "Errors.Backup.NoFile"), string.Empty);
        }
        else
        {
            await using var stream = file.OpenReadStream();
            await RestoreAsync(new RestoreBackupCommand(stream, null));
        }

        await LoadAsync();
        return Page();
    }

    private async Task RestoreAsync(RestoreBackupCommand command)
    {
        var result = await restore.HandleAsync(command, Ct);
        if (result.IsSuccess)
        {
            Restored = result.Value;
            Report(Result.Success(), "The data was restored from the backup.");
        }
        else
        {
            Report(result.Error, string.Empty);
        }
    }

    private void Report(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
    }

    private async Task LoadAsync()
    {
        var result = await list.HandleAsync(new ListBackupsQuery(), Ct);
        Backups = result.IsSuccess ? result.Value : [];
    }
}
