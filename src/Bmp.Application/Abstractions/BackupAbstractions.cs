namespace Bmp.Application.Abstractions;

/// <summary>One saved backup file: the name it is kept under, its size, when it was made, and why (manual, daily, before a restore).</summary>
public sealed record BackupInfo(string Name, long SizeBytes, DateTime CreatedAtUtc, string Kind);

/// <summary>What a restore did, for the page and the log.</summary>
public sealed record RestoreOutcome(int Tables, long Rows, int Attachments, string SafetyBackup);

/// <summary>Why a backup file could not be used. <see cref="Key"/> is a localisation key (Errors.Backup.*).</summary>
public sealed class BackupException(string key) : Exception(key)
{
    public string Key { get; } = key;
}

/// <summary>
/// A copy of everything the platform keeps: every table of the database and the attached files, in one zip, saved on the server and
/// downloadable. Restoring replaces all of it with the copy. Implemented in Infrastructure, which owns the database connection.
/// </summary>
public interface IBackupService
{
    /// <summary>Writes a new backup beside the older ones and removes the oldest beyond the number to keep (never a "before restore" copy).</summary>
    Task<BackupInfo> CreateAsync(string kind, CancellationToken cancellationToken);

    IReadOnlyList<BackupInfo> List();

    /// <summary>The file for download, or null when there is no such backup.</summary>
    Stream? Open(string name);

    bool Delete(string name);

    /// <summary>Replaces the data with a backup file's. Makes a safety backup first. Throws <see cref="BackupException"/> when the file cannot be used; nothing has changed then.</summary>
    Task<RestoreOutcome> RestoreAsync(Stream backup, CancellationToken cancellationToken);
}
