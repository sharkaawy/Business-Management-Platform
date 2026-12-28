using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Bmp.Standalone.Tests;

/// <summary>The platform admin's backups: made, downloaded, restored over changed data, refused when they do not fit, deleted.</summary>
public sealed partial class StandaloneHostTests
{
    [GeneratedRegex("<a [^>]*href=\"[^\"]*name=(bmp-backup-[0-9-]+(?:-[a-z]+)*\\.zip)[^\"]*\"")]
    private static partial Regex BackupLink();

    private static string Sql => Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")!;

    private static async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new SqlConnection(Sql);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(Sql);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<HttpClient> SignInPlatformAdminAsync()
    {
        var client = Client();
        client.DefaultRequestHeaders.Add("Cookie", $"{Bmp.Web.Localization.CultureSetup.CookieName}={Uri.EscapeDataString(Bmp.Web.Localization.CultureSetup.CookieValue("en"))}"); // the messages are asserted in English
        var token = RequestVerificationToken().Match(await client.GetStringAsync("/Account/Login")).Groups[1].Value;
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = "admin@bmp.local",
            ["Input.Password"] = fixture.Secret("PlatformAdmin:Password"),
            ["__RequestVerificationToken"] = token,
        }));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        return client;
    }

    [Fact]
    public async Task The_platform_admin_backs_up_restores_over_changed_data_and_a_wrong_version_is_refused()
    {
        // a company's own members cannot even open the page
        var owner = await SignInAsync("owner@alnoor.demo");
        (await owner.GetAsync("/Admin/Backups")).StatusCode.ShouldNotBe(HttpStatusCode.OK);

        var admin = await SignInPlatformAdminAsync();
        (await admin.GetAsync("/Admin/Backups")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // an attached file, as the store keeps it: under attachments/<activity>/<file>
        var attachment = Path.Combine(fixture.DataDirectory, "attachments", new string('a', 32), new string('b', 32));
        Directory.CreateDirectory(Path.GetDirectoryName(attachment)!);
        await File.WriteAllTextAsync(attachment, "the signed contract");

        var made = await PostAsync(admin, "/Admin/Backups", "/Admin/Backups?handler=Create", []);
        made.StatusCode.ShouldBe(HttpStatusCode.OK, (await made.Content.ReadAsStringAsync())[..Math.Min(1500, (await made.Content.ReadAsStringAsync()).Length)]);
        var page = await made.Content.ReadAsStringAsync();
        page.ShouldContain("Backup created.");
        var name = BackupLink().Match(page).Groups[1].Value;
        name.ShouldNotBeEmpty();

        // the download is a zip with the manifest and the tables
        var download = await admin.GetAsync($"/Admin/Backups?handler=Download&name={name}");
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        download.Content.Headers.ContentType!.MediaType.ShouldBe("application/zip");
        var bytes = await download.Content.ReadAsByteArrayAsync();
        using (var zip = new ZipArchive(new MemoryStream(bytes)))
        {
            zip.GetEntry("manifest.json").ShouldNotBeNull();
            zip.Entries.Count(e => e.FullName.StartsWith("data/", StringComparison.Ordinal)).ShouldBeGreaterThan(40);
        }

        // change the data after the backup: a rename, and a row that did not exist
        var original = await ScalarAsync<string>("SELECT TOP 1 [Name] FROM [platform].[Activity] ORDER BY [Id]");
        var count = await ScalarAsync<int>("SELECT COUNT(*) FROM [platform].[Activity]");
        await ExecuteAsync("UPDATE [platform].[Activity] SET [Name] = N'Changed after the backup'");
        File.Delete(attachment);
        (await ScalarAsync<string>("SELECT TOP 1 [Name] FROM [platform].[Activity] ORDER BY [Id]")).ShouldBe("Changed after the backup");

        // a backup of another version is refused and changes nothing
        using (var other = new MemoryStream())
        {
            using (var source = new ZipArchive(new MemoryStream(bytes)))
            using (var target = new ZipArchive(other, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var entry in source.Entries)
                {
                    await using var read = entry.Open();
                    await using var write = target.CreateEntry(entry.FullName).Open();
                    if (entry.FullName == "manifest.json")
                    {
                        var text = await new StreamReader(read).ReadToEndAsync();
                        await write.WriteAsync(Encoding.UTF8.GetBytes(Regex.Replace(text, "\"migration\": \"[^\"]*\"", "\"migration\": \"19990101000000_Old\"")));
                    }
                    else
                    {
                        await read.CopyToAsync(write);
                    }
                }
            }

            var token = RequestVerificationToken().Match(await admin.GetStringAsync("/Admin/Backups")).Groups[1].Value;
            var form = new MultipartFormDataContent
            {
                { new StringContent(token), "__RequestVerificationToken" },
                { new StringContent("true"), "Confirm" },
                { new ByteArrayContent(other.ToArray()), "Upload", "other.zip" },
            };
            var refused = await admin.PostAsync("/Admin/Backups?handler=RestoreUpload", form);
            (await refused.Content.ReadAsStringAsync()).ShouldContain("different version");
        }

        (await ScalarAsync<string>("SELECT TOP 1 [Name] FROM [platform].[Activity] ORDER BY [Id]")).ShouldBe("Changed after the backup");

        // not confirmed: nothing happens either
        var unconfirmed = await PostAsync(admin, "/Admin/Backups", $"/Admin/Backups?handler=Restore&name={name}", []);
        (await unconfirmed.Content.ReadAsStringAsync()).ShouldContain("Tick the box");
        (await ScalarAsync<string>("SELECT TOP 1 [Name] FROM [platform].[Activity] ORDER BY [Id]")).ShouldBe("Changed after the backup");

        // the real restore puts everything back
        var restored = await PostAsync(admin, "/Admin/Backups", $"/Admin/Backups?handler=Restore&name={name}", new() { ["Confirm"] = "true" });
        var after = await restored.Content.ReadAsStringAsync();
        after.ShouldContain("The data was restored from the backup.");
        after.ShouldContain("before-restore");
        (await ScalarAsync<string>("SELECT TOP 1 [Name] FROM [platform].[Activity] ORDER BY [Id]")).ShouldBe(original);
        (await ScalarAsync<int>("SELECT COUNT(*) FROM [platform].[Activity]")).ShouldBe(count);
        (await File.ReadAllTextAsync(attachment)).ShouldBe("the signed contract");

        // the protections are back on: foreign keys trusted, the audit log append-only again
        (await ScalarAsync<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE is_not_trusted = 1 OR is_disabled = 1")).ShouldBe(0);
        (await ScalarAsync<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled = 1")).ShouldBe(0);
        var deleteAudit = async () => await ExecuteAsync("DELETE FROM [audit].[AuditLog]");
        (await Should.ThrowAsync<SqlException>(deleteAudit)).Number.ShouldBe(51004);

        // the app still works for the company after the restore
        (await owner.GetAsync("/Products")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // deleting a backup
        var safety = BackupLink().Matches(after).Select(m => m.Groups[1].Value).First(n => n.Contains("before-restore", StringComparison.Ordinal));
        var deleted = await PostAsync(admin, "/Admin/Backups", $"/Admin/Backups?handler=Delete&name={safety}", []);
        var listing = await deleted.Content.ReadAsStringAsync();
        listing.ShouldContain("Backup deleted.");
        BackupLink().Matches(listing).Select(m => m.Groups[1].Value).ShouldNotContain(safety); // the language switch still carries the address, the list does not
    }
}
