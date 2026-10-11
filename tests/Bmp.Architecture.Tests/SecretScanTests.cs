using System.Text.Json;
using System.Text.RegularExpressions;

namespace Bmp.Architecture.Tests;

/// <summary>
/// OWASP A02/A05: no credential lives in a file that is committed. Passwords, keys and tokens come from user secrets,
/// environment variables or the machine store (<c>deploy/first-deploy.md</c>). The settings files hold shapes and placeholders only.
/// </summary>
public sealed partial class SecretScanTests
{
    private static readonly string[] SecretNames = ["password", "pwd", "secret", "signingkey", "apikey", "token", "privatekey"];

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("src was not found above " + AppContext.BaseDirectory), "src");
    }

    private static IEnumerable<(string Path, string Key, string Value)> Strings(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    foreach (var found in Strings(property.Value, path + ":" + property.Name))
                    {
                        yield return found;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var found in Strings(item, path))
                    {
                        yield return found;
                    }
                }

                break;
            case JsonValueKind.String:
                yield return (path, path[(path.LastIndexOf(':') + 1)..], element.GetString() ?? string.Empty);
                break;
        }
    }

    [Fact]
    public void The_committed_settings_files_hold_no_password_key_or_token()
    {
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(SourceRoot(), "appsettings*.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var (path, key, value) in Strings(document.RootElement, string.Empty))
            {
                var name = Path.GetFileName(file);
                if (ConnectionPassword().IsMatch(value))
                {
                    found.Add($"{name} {path}: a connection string carries a password");
                }
                else if (value.Length > 0 && SecretNames.Any(s => key.Contains(s, StringComparison.OrdinalIgnoreCase)) && !key.EndsWith("Thumbprint", StringComparison.OrdinalIgnoreCase))
                {
                    found.Add($"{name} {path}: a secret value is committed");
                }
            }
        }

        found.Count.ShouldBe(0, string.Join(" | ", found) + " -- move it to user secrets (dotnet user-secrets) or an environment variable");
    }

    [Fact]
    public void The_ignore_file_keeps_local_secret_files_out_of_the_repository()
    {
        var dir = new DirectoryInfo(SourceRoot()).Parent!;
        var ignore = File.ReadAllText(Path.Combine(dir.FullName, ".gitignore"));
        ignore.ShouldContain(".env");
        ignore.ShouldContain("appsettings.Local.json");
    }

    [GeneratedRegex(@"(?i)\b(password|pwd)\s*=\s*[^;\s]+")]
    private static partial Regex ConnectionPassword();
}
