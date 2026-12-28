using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;

namespace Bmp.Application.Admin;

public sealed record ListBackupsQuery : IQuery<Result<IReadOnlyList<BackupInfo>>>;

public sealed record CreateBackupCommand : ICommand<Result<BackupInfo>>;

public sealed record DeleteBackupCommand(string Name) : ICommand<Result>;

public sealed record BackupDownload(string Name, Stream Content);

public sealed record GetBackupQuery(string Name) : IQuery<Result<BackupDownload>>;

/// <summary>Restores from a file the platform admin uploaded, or from one of the backups kept on the server (<see cref="Name"/>).</summary>
public sealed record RestoreBackupCommand(Stream? Upload, string? Name) : ICommand<Result<RestoreOutcome>>;

internal static partial class BackupNames
{
    [GeneratedRegex("^bmp-backup-[0-9]{8}-[0-9]{6}(-[a-z]+(-[a-z]+)*)?\\.zip$")]
    private static partial Regex Pattern();

    public static bool IsValid(string? name) => name is not null && Pattern().IsMatch(name);
}

[PlatformAdminOnly]
public sealed class ListBackupsHandler(IBackupService backups) : IHandler<ListBackupsQuery, Result<IReadOnlyList<BackupInfo>>>
{
    public Task<Result<IReadOnlyList<BackupInfo>>> HandleAsync(ListBackupsQuery request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Success(backups.List()));
}

[PlatformAdminOnly]
public sealed class CreateBackupHandler(IBackupService backups, IAuditWriter audit, IAppDbContext db) : IHandler<CreateBackupCommand, Result<BackupInfo>>
{
    public async Task<Result<BackupInfo>> HandleAsync(CreateBackupCommand request, CancellationToken cancellationToken = default)
    {
        BackupInfo info;
        try
        {
            info = await backups.CreateAsync("manual", cancellationToken);
        }
        catch (BackupException ex)
        {
            return Error.Validation("BKP-5", ex.Key);
        }

        audit.Record("Backup.Created", "Backup", info.Name, newValues: new { info.SizeBytes });
        await db.SaveChangesAsync(cancellationToken);
        return info;
    }
}

[PlatformAdminOnly]
public sealed class DeleteBackupHandler(IBackupService backups, IAuditWriter audit, IAppDbContext db) : IHandler<DeleteBackupCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteBackupCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!BackupNames.IsValid(request.Name) || !backups.Delete(request.Name))
        {
            return Error.NotFound("BKP-1", "Errors.Backup.NotFound");
        }

        audit.Record("Backup.Deleted", "Backup", request.Name);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[PlatformAdminOnly]
public sealed class GetBackupHandler(IBackupService backups) : IHandler<GetBackupQuery, Result<BackupDownload>>
{
    public Task<Result<BackupDownload>> HandleAsync(GetBackupQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var stream = BackupNames.IsValid(request.Name) ? backups.Open(request.Name) : null;
        return Task.FromResult<Result<BackupDownload>>(stream is null
            ? Error.NotFound("BKP-1", "Errors.Backup.NotFound")
            : new BackupDownload(request.Name, stream));
    }
}

[PlatformAdminOnly]
public sealed class RestoreBackupHandler(IBackupService backups, IAuditWriter audit, IAppDbContext db) : IHandler<RestoreBackupCommand, Result<RestoreOutcome>>
{
    public async Task<Result<RestoreOutcome>> HandleAsync(RestoreBackupCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Stream? source = request.Upload;
        var opened = false;
        if (source is null)
        {
            source = BackupNames.IsValid(request.Name) ? backups.Open(request.Name!) : null;
            opened = true;
        }

        if (source is null)
        {
            return Error.Validation("BKP-2", "Errors.Backup.NoFile");
        }

        try
        {
            var outcome = await backups.RestoreAsync(source, cancellationToken);

            // After the restore, so the entry is in the data that now stands (the restored audit log would not hold it otherwise).
            audit.Record("Backup.Restored", "Backup", request.Name ?? "upload", newValues: new { outcome.Tables, outcome.Rows, outcome.Attachments, outcome.SafetyBackup });
            await db.SaveChangesAsync(cancellationToken);
            return outcome;
        }
        catch (BackupException ex)
        {
            return Error.Validation("BKP-3", ex.Key);
        }
        finally
        {
            if (opened)
            {
                await source.DisposeAsync();
            }
        }
    }
}
