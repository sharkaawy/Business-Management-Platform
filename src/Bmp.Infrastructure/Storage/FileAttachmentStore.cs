using System.Text.RegularExpressions;
using Bmp.Application.Catalog;

namespace Bmp.Infrastructure.Storage;

/// <summary>
/// ISO-5: files sit under a per-Activity folder inside one root (<c>Storage:AttachmentsRoot</c>, default
/// <c>App_Data/attachments</c>). Keys are validated, so no caller can reach outside the root.
/// </summary>
internal sealed partial class FileAttachmentStore : IAttachmentStore
{
    private readonly string _root;

    public FileAttachmentStore(string? configuredRoot)
    {
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredRoot) ? Path.Combine(AppContext.BaseDirectory, "App_Data", "attachments") : configuredRoot);
    }

    [GeneratedRegex("^[0-9a-f]{32}/[0-9a-f]{32}$")]
    private static partial Regex KeyPattern();

    public async Task SaveAsync(string key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content.ToArray(), cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        Stream? stream = File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true) : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        if (!KeyPattern().IsMatch(key))
        {
            throw new ArgumentException("Not an attachment key.", nameof(key));
        }

        var full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Not an attachment key.", nameof(key));
        }

        return full;
    }
}
