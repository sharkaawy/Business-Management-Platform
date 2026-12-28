using System.Buffers;
using System.Data;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Bmp.Infrastructure.Backup;

/// <summary>
/// A backup is a zip: <c>manifest.json</c>, one <c>data/NNNN.jsonl</c> per table (a JSON array per row) and the attached files under
/// <c>attachments/</c>. It is read and written through ordinary SQL, so it works wherever the application's own login works, including a
/// shared web host where SQL Server's native BACKUP DATABASE cannot be used (it writes on the database server's disk).
/// Restoring needs the same database version as the backup (the last migration is compared), replaces every row inside one transaction, and
/// puts the files back. The append-only triggers are switched off only for that transaction and are on again before it commits.
/// </summary>
internal sealed partial class DatabaseBackupService(
    string connectionString,
    string directory,
    string attachmentsRoot,
    int keepDaily,
    IClock clock,
    IMemoryCache cache,
    ILogger<DatabaseBackupService> logger) : IBackupService
{
    private const int Format = 1;
    private const int BatchRows = 2000;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [GeneratedRegex("^bmp-backup-[0-9]{8}-[0-9]{6}(-(?<kind>[a-z]+(-[a-z]+)*))?\\.zip$")]
    private static partial Regex FileName();

    [GeneratedRegex("^attachments/[0-9a-f]{32}/[0-9a-f]{32}$")]
    private static partial Regex AttachmentEntry();

    [GeneratedRegex("^data/[0-9]{4}\\.jsonl$")]
    private static partial Regex DataEntry();

    private sealed record Column(string Name, string Type);

    private sealed record TableEntry(string Name, string File, long Rows, List<Column> Columns);

    private sealed record Manifest(int Format, DateTime CreatedAtUtc, string Kind, string Migration, List<TableEntry> Tables, int Attachments);

    public IReadOnlyList<BackupInfo> List()
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "bmp-backup-*.zip")
            .Select(path => new FileInfo(path))
            .Select(file => (file, match: FileName().Match(file.Name)))
            .Where(x => x.match.Success)
            .Select(x => new BackupInfo(x.file.Name, x.file.Length, x.file.LastWriteTimeUtc, x.match.Groups["kind"].Success ? x.match.Groups["kind"].Value : "manual"))
            .OrderByDescending(b => b.CreatedAtUtc)
            .ThenByDescending(b => b.Name, StringComparer.Ordinal)
            .ToList();
    }

    public Stream? Open(string name)
    {
        var path = PathOf(name);
        return path is not null && File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true) : null;
    }

    public bool Delete(string name)
    {
        var path = PathOf(name);
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    private string? PathOf(string name) => FileName().IsMatch(name) ? Path.Combine(directory, name) : null;

    public async Task<BackupInfo> CreateAsync(string kind, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            return await WriteBackupAsync(kind, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<BackupInfo> WriteBackupAsync(string kind, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var now = clock.UtcNow.UtcDateTime;
        var suffix = kind == "manual" ? string.Empty : "-" + kind;
        var name = $"bmp-backup-{now:yyyyMMdd-HHmmss}{suffix}.zip";
        while (File.Exists(Path.Combine(directory, name)))
        {
            now = now.AddSeconds(1); // two backups in one second must not replace each other
            name = $"bmp-backup-{now:yyyyMMdd-HHmmss}{suffix}.zip";
        }

        var finalPath = Path.Combine(directory, name);
        var temp = finalPath + ".part";

        try
        {
            await using (var file = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false))
            await using (var connection = new SqlConnection(connectionString))
            {
                await connection.OpenAsync(cancellationToken);
                await using var transaction = await BeginConsistentReadAsync(connection, cancellationToken);
                var migration = await LastMigrationAsync(connection, transaction, cancellationToken);
                var tables = new List<TableEntry>();
                var index = 0;
                foreach (var (schema, table) in await TablesAsync(connection, transaction, cancellationToken))
                {
                    var columns = await ColumnsAsync(connection, transaction, schema, table, cancellationToken);
                    var entry = zip.CreateEntry($"data/{++index:0000}.jsonl", CompressionLevel.Optimal);
                    long rows;
                    await using (var output = entry.Open())
                    {
                        rows = await DumpTableAsync(connection, transaction, schema, table, columns, output, cancellationToken);
                    }

                    tables.Add(new TableEntry($"[{schema}].[{table}]", $"data/{index:0000}.jsonl", rows, columns));
                }

                await transaction.CommitAsync(cancellationToken);

                var attachments = 0;
                foreach (var path in AttachmentFiles())
                {
                    var key = Path.GetRelativePath(attachmentsRoot, path).Replace(Path.DirectorySeparatorChar, '/');
                    var entry = zip.CreateEntry("attachments/" + key, CompressionLevel.NoCompression);
                    await using var output = entry.Open();
                    await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
                    await input.CopyToAsync(output, cancellationToken);
                    attachments++;
                }

                var manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                await using var manifestOut = manifestEntry.Open();
                await JsonSerializer.SerializeAsync(manifestOut, new Manifest(Format, now, kind, migration, tables, attachments), ManifestJson, cancellationToken);
            }

            File.Move(temp, finalPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            throw;
        }

        ApplyRetention();
        var info = new FileInfo(finalPath);
        logger.LogInformation("Backup {Name} written: {Size} bytes", name, info.Length);
        return new BackupInfo(name, info.Length, now, kind);
    }

    /// <summary>
    /// One moment in time: snapshot isolation when the database has it switched on (nobody is blocked), otherwise repeatable read (writers wait for the
    /// few seconds the copy takes). The database's settings are never changed from here.
    /// </summary>
    private async Task<SqlTransaction> BeginConsistentReadAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var check = connection.CreateCommand();
        check.CommandText = "SELECT snapshot_isolation_state FROM sys.databases WHERE database_id = DB_ID()";
        var snapshot = Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 1;
        if (!snapshot)
        {
            logger.LogInformation("Snapshot isolation is off in this database: the backup reads with repeatable read, so writers wait while it runs.");
        }

        return (SqlTransaction)await connection.BeginTransactionAsync(snapshot ? IsolationLevel.Snapshot : IsolationLevel.RepeatableRead, cancellationToken);
    }

    private IEnumerable<string> AttachmentFiles()
    {
        if (!Directory.Exists(attachmentsRoot))
        {
            yield break;
        }

        foreach (var activity in Directory.EnumerateDirectories(attachmentsRoot))
        {
            foreach (var file in Directory.EnumerateFiles(activity))
            {
                var key = Path.GetRelativePath(attachmentsRoot, file).Replace(Path.DirectorySeparatorChar, '/');
                if (AttachmentEntry().IsMatch("attachments/" + key))
                {
                    yield return file;
                }
            }
        }
    }

    private void ApplyRetention()
    {
        foreach (var (kind, keep) in new[] { ("daily", keepDaily), ("before-restore", 3) })
        {
            foreach (var old in List().Where(b => b.Kind == kind).Skip(Math.Max(keep, 1)))
            {
                try
                {
                    Delete(old.Name);
                }
                catch (IOException ex)
                {
                    logger.LogWarning(ex, "Old backup {Name} could not be removed now; it is tried again with the next backup.", old.Name);
                }
            }
        }
    }

    private static async Task<string> LastMigrationAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT TOP 1 [MigrationId] FROM [ops].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC";
        return (string?)await command.ExecuteScalarAsync(cancellationToken) ?? string.Empty;
    }

    private static async Task<List<(string Schema, string Table)>> TablesAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT s.name, t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE t.is_ms_shipped = 0 AND t.name NOT IN (N'__EFMigrationsHistory', N'sysdiagrams')
            ORDER BY s.name, t.name
            """;
        var list = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add((reader.GetString(0), reader.GetString(1)));
        }

        return list;
    }

    /// <summary>The columns a row can be copied through: not computed, not the row-version stamp the database sets itself.</summary>
    private static async Task<List<Column>> ColumnsAsync(SqlConnection connection, SqlTransaction transaction, string schema, string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT c.name, TYPE_NAME(c.user_type_id)
            FROM sys.columns c
            WHERE c.object_id = OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@table)) AND c.is_computed = 0 AND TYPE_NAME(c.user_type_id) <> N'timestamp'
            ORDER BY c.column_id
            """;
        command.Parameters.AddWithValue("@schema", schema);
        command.Parameters.AddWithValue("@table", table);
        var list = new List<Column>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new Column(reader.GetString(0), reader.GetString(1)));
        }

        return list;
    }

    private static async Task<long> DumpTableAsync(
        SqlConnection connection, SqlTransaction transaction, string schema, string table, List<Column> columns, Stream output, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = 0;
        command.CommandText = $"SELECT {string.Join(", ", columns.Select(c => Quote(c.Name)))} FROM {Quote(schema)}.{Quote(table)}";
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
        var buffer = new ArrayBufferWriter<byte>(4096);
        using var writer = new Utf8JsonWriter(buffer);
        long rows = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            buffer.Clear();
            writer.Reset(buffer);
            writer.WriteStartArray();
            for (var i = 0; i < columns.Count; i++)
            {
                WriteValue(writer, columns[i].Type, reader, i);
            }

            writer.WriteEndArray();
            writer.Flush();
            await output.WriteAsync(buffer.WrittenMemory, cancellationToken);
            output.WriteByte((byte)'\n');
            rows++;
        }

        return rows;
    }

    private static void WriteValue(Utf8JsonWriter writer, string type, SqlDataReader reader, int i)
    {
        if (reader.IsDBNull(i))
        {
            writer.WriteNullValue();
            return;
        }

        switch (type)
        {
            case "bit": writer.WriteBooleanValue(reader.GetBoolean(i)); break;
            case "tinyint": writer.WriteNumberValue(reader.GetByte(i)); break;
            case "smallint": writer.WriteNumberValue(reader.GetInt16(i)); break;
            case "int": writer.WriteNumberValue(reader.GetInt32(i)); break;
            case "bigint": writer.WriteNumberValue(reader.GetInt64(i)); break;
            case "decimal" or "numeric" or "money" or "smallmoney": writer.WriteNumberValue(reader.GetDecimal(i)); break;
            case "real": writer.WriteNumberValue(reader.GetFloat(i)); break;
            case "float": writer.WriteNumberValue(reader.GetDouble(i)); break;
            case "uniqueidentifier": writer.WriteStringValue(reader.GetGuid(i)); break;
            case "date" or "datetime" or "datetime2" or "smalldatetime": writer.WriteStringValue(reader.GetDateTime(i).ToString("O", CultureInfo.InvariantCulture)); break;
            case "datetimeoffset": writer.WriteStringValue(reader.GetDateTimeOffset(i).ToString("O", CultureInfo.InvariantCulture)); break;
            case "time": writer.WriteStringValue(reader.GetTimeSpan(i).ToString("c", CultureInfo.InvariantCulture)); break;
            case "binary" or "varbinary" or "image": writer.WriteBase64StringValue(reader.GetFieldValue<byte[]>(i)); break;
            case "char" or "varchar" or "nchar" or "nvarchar" or "text" or "ntext" or "xml": writer.WriteStringValue(reader.GetString(i)); break;
            default: throw new BackupException("Errors.Backup.UnsupportedColumn");
        }
    }

    private static object ReadValue(string type, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return DBNull.Value;
        }

        return type switch
        {
            "bit" => value.GetBoolean(),
            "tinyint" => value.GetByte(),
            "smallint" => value.GetInt16(),
            "int" => value.GetInt32(),
            "bigint" => value.GetInt64(),
            "decimal" or "numeric" or "money" or "smallmoney" => value.GetDecimal(),
            "real" => (float)value.GetDouble(),
            "float" => value.GetDouble(),
            "uniqueidentifier" => value.GetGuid(),
            "date" or "datetime" or "datetime2" or "smalldatetime" => DateTime.Parse(value.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            "datetimeoffset" => DateTimeOffset.Parse(value.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            "time" => TimeSpan.ParseExact(value.GetString()!, "c", CultureInfo.InvariantCulture),
            "binary" or "varbinary" or "image" => value.GetBytesFromBase64(),
            "char" or "varchar" or "nchar" or "nvarchar" or "text" or "ntext" or "xml" => value.GetString()!,
            _ => throw new BackupException("Errors.Backup.UnsupportedColumn"),
        };
    }

    public async Task<RestoreOutcome> RestoreAsync(Stream backup, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        var temp = Path.Combine(Path.GetTempPath(), "bmp-restore-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await using (var copy = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await backup.CopyToAsync(copy, cancellationToken);
            }

            ZipArchive zip;
            try
            {
                zip = ZipFile.OpenRead(temp);
            }
            catch (InvalidDataException)
            {
                throw new BackupException("Errors.Backup.NotABackup");
            }

            using (zip)
            {
                var manifest = await ReadManifestAsync(zip, cancellationToken);
                await CheckAgainstDatabaseAsync(manifest, cancellationToken);

                // The way back if the restore turns out to be a mistake.
                var safety = await WriteBackupAsync("before-restore", cancellationToken);

                long rows;
                try
                {
                    rows = await ReplaceRowsAsync(zip, manifest, cancellationToken);
                }
                catch (BackupException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Restore failed; the database was left as it was.");
                    throw new BackupException("Errors.Backup.RestoreFailed");
                }

                (cache as MemoryCache)?.Clear(); // permissions and settings read before the restore are out of date
                int files;
                try
                {
                    files = await RestoreAttachmentsAsync(zip, cancellationToken);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // the data is already the backup's: say so, and where the way back is
                    logger.LogError(ex, "The data was restored but the attached files could not be written. Safety copy: {Safety}", safety.Name);
                    throw new BackupException("Errors.Backup.FilesFailed");
                }

                logger.LogWarning("Database restored from a backup made {Created:u}: {Tables} tables, {Rows} rows, {Files} files. Safety copy: {Safety}", manifest.CreatedAtUtc, manifest.Tables.Count, rows, files, safety.Name);
                return new RestoreOutcome(manifest.Tables.Count, rows, files, safety.Name);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            Gate.Release();
        }
    }

    private static async Task<Manifest> ReadManifestAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        var entry = zip.GetEntry("manifest.json");
        if (entry is null || entry.Length > 4 * 1024 * 1024)
        {
            throw new BackupException("Errors.Backup.NotABackup");
        }

        Manifest? manifest;
        try
        {
            await using var stream = entry.Open();
            manifest = await JsonSerializer.DeserializeAsync<Manifest>(stream, ManifestJson, cancellationToken);
        }
        catch (JsonException)
        {
            throw new BackupException("Errors.Backup.NotABackup");
        }

        if (manifest is null || manifest.Format != Format || manifest.Tables is null)
        {
            throw new BackupException("Errors.Backup.NotABackup");
        }

        foreach (var table in manifest.Tables)
        {
            if (!DataEntry().IsMatch(table.File) || zip.GetEntry(table.File) is null || table.Columns is null)
            {
                throw new BackupException("Errors.Backup.NotABackup");
            }
        }

        return manifest;
    }

    /// <summary>The copy must come from the same database version, and describe every table this database has.</summary>
    private async Task CheckAgainstDatabaseAsync(Manifest manifest, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var migration = await LastMigrationAsync(connection, null!, cancellationToken);
        if (!string.Equals(migration, manifest.Migration, StringComparison.Ordinal))
        {
            throw new BackupException("Errors.Backup.OtherVersion");
        }

        var here = (await TablesAsync(connection, null!, cancellationToken)).Select(t => $"[{t.Schema}].[{t.Table}]").ToHashSet(StringComparer.Ordinal);
        var there = manifest.Tables.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        if (!here.SetEquals(there))
        {
            throw new BackupException("Errors.Backup.OtherVersion");
        }
    }

    private async Task<long> ReplaceRowsAsync(ZipArchive zip, Manifest manifest, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        async Task Run(string sql)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 0;
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var table in manifest.Tables)
        {
            await Run($"ALTER TABLE {table.Name} NOCHECK CONSTRAINT ALL; DISABLE TRIGGER ALL ON {table.Name};");
        }

        foreach (var table in manifest.Tables)
        {
            await Run($"DELETE FROM {table.Name}");
        }

        long total = 0;
        foreach (var table in manifest.Tables)
        {
            total += await LoadTableAsync(zip, connection, transaction, table, cancellationToken);
        }

        foreach (var table in manifest.Tables)
        {
            // WITH CHECK: a copy that does not hold together is refused, and the transaction takes everything back.
            await Run($"ENABLE TRIGGER ALL ON {table.Name}; ALTER TABLE {table.Name} WITH CHECK CHECK CONSTRAINT ALL;");
        }

        await transaction.CommitAsync(cancellationToken);
        return total;
    }

    private static async Task<long> LoadTableAsync(ZipArchive zip, SqlConnection connection, SqlTransaction transaction, TableEntry table, CancellationToken cancellationToken)
    {
        if (table.Rows == 0)
        {
            return 0;
        }

        var data = new DataTable();
        foreach (var column in table.Columns)
        {
            data.Columns.Add(column.Name, typeof(object));
        }

        using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls | SqlBulkCopyOptions.TableLock, transaction)
        {
            DestinationTableName = table.Name,
            BulkCopyTimeout = 0,
            BatchSize = BatchRows,
        };
        foreach (var column in table.Columns)
        {
            bulk.ColumnMappings.Add(column.Name, column.Name);
        }

        await using var stream = zip.GetEntry(table.File)!.Open();
        using var lines = new StreamReader(stream, Encoding.UTF8);
        long count = 0;
        string? line;
        while ((line = await lines.ReadLineAsync(cancellationToken)) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            using var json = JsonDocument.Parse(line);
            var items = json.RootElement;
            if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != table.Columns.Count)
            {
                throw new BackupException("Errors.Backup.NotABackup");
            }

            var row = data.NewRow();
            var c = 0;
            foreach (var item in items.EnumerateArray())
            {
                row[c] = ReadValue(table.Columns[c].Type, item);
                c++;
            }

            data.Rows.Add(row);
            count++;
            if (data.Rows.Count >= BatchRows)
            {
                await bulk.WriteToServerAsync(data, cancellationToken);
                data.Clear();
            }
        }

        if (data.Rows.Count > 0)
        {
            await bulk.WriteToServerAsync(data, cancellationToken);
        }

        return count == table.Rows ? count : throw new BackupException("Errors.Backup.NotABackup");
    }

    private async Task<int> RestoreAttachmentsAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        var count = 0;
        var root = Path.GetFullPath(attachmentsRoot);
        foreach (var entry in zip.Entries.Where(e => AttachmentEntry().IsMatch(e.FullName)))
        {
            var path = Path.GetFullPath(Path.Combine(root, entry.FullName["attachments/".Length..].Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var input = entry.Open();
            await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await input.CopyToAsync(output, cancellationToken);
            count++;
        }

        return count;
    }

    private static string Quote(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
}
