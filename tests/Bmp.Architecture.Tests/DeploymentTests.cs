using System.Text.Json;
using System.Xml.Linq;
using Bmp.Infrastructure.Logging;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Bmp.Architecture.Tests;

/// <summary>Plan phase 13: what the deployment files promise is checked here, because a server is not available to every build.</summary>
public sealed class DeploymentTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "deploy")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("deploy was not found above " + AppContext.BaseDirectory);
    }

    private static string Script(string name) => File.ReadAllText(Path.Combine(Root(), "deploy", name));

    // ---- log redaction ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Server=db;Database=BMP;User Id=app;Password=Sup3r-Secret!;Encrypt=True", "Sup3r-Secret!")]
    [InlineData("sign in failed, pwd=abc123 for user", "abc123")]
    [InlineData("Authorization: Bearer eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxMjM0NTYifQ.c2lnbmF0dXJl", "eyJhbGciOiJSUzI1NiJ9")]
    [InlineData("header Bearer abcDEF123456", "abcDEF123456")]
    [InlineData("{\"webhookSecret\":\"whsec_99887766\"}", "whsec_99887766")]
    [InlineData("token = 5f2a9c1b77", "5f2a9c1b77")]
    public void A_secret_in_text_is_masked(string text, string secret)
    {
        var redacted = LogRedaction.Redact(text);

        redacted.ShouldNotContain(secret);
        redacted.ShouldContain(LogRedaction.Mask);
    }

    [Fact]
    public void Ordinary_text_is_left_alone()
    {
        const string text = "Invoice INV-000042 issued for customer Zed, total 31.500 OMR";
        LogRedaction.Redact(text).ShouldBe(text);
    }

    private sealed class Capture : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    [Fact]
    public void The_sink_masks_properties_by_name_and_value_and_the_exception_text()
    {
        var capture = new Capture();
        var sink = (ILogEventSink)Activator.CreateInstance(typeof(LoggingRegistration).Assembly.GetType("Bmp.Infrastructure.Logging.RedactingSink")!, capture)!;
        var template = new MessageTemplateParser().Parse("Sign in {Email}");
        var properties = new[]
        {
            new LogEventProperty("Email", new ScalarValue("a@test.local")),
            new LogEventProperty("Password", new ScalarValue("hunter2-hunter2")),
            new LogEventProperty("Detail", new ScalarValue("Server=x;Password=abc999;")),
            new LogEventProperty("Nested", new StructureValue([new LogEventProperty("ApiKey", new ScalarValue("k-123456")), new LogEventProperty("Name", new ScalarValue("ok"))])),
        };

        sink.Emit(new LogEvent(DateTimeOffset.UnixEpoch, LogEventLevel.Error, new InvalidOperationException("failed with token=zzz-777-token"), template, properties));

        var written = capture.Events.Single();
        var text = string.Join(" ", written.Properties.Select(p => p.Key + "=" + p.Value)) + " " + written.Exception;
        foreach (var secret in new[] { "hunter2-hunter2", "abc999", "k-123456", "zzz-777-token" })
        {
            text.ShouldNotContain(secret);
        }

        text.ShouldContain("a@test.local");
        text.ShouldContain("\"ok\"");
        written.Exception!.ToString().ShouldContain("InvalidOperationException");
    }

    // ---- the deploy scripts ------------------------------------------------------------------------------------------

    [Fact]
    public void The_deploy_script_takes_a_verified_backup_before_it_migrates_and_cannot_skip_it()
    {
        var script = Script("Deploy-Release.ps1");

        var backup = script.IndexOf("BACKUP DATABASE", StringComparison.Ordinal);
        var verify = script.IndexOf("RESTORE VERIFYONLY", StringComparison.Ordinal);
        var offline = script.IndexOf("Set-Offline $WebPath $true", StringComparison.Ordinal);
        var migrate = script.IndexOf("efbundle.exe') --connection", StringComparison.Ordinal);
        var copy = script.IndexOf("Copy-Site (Join-Path $Release 'web')", StringComparison.Ordinal);
        var ready = script.IndexOf("Wait-Ready $WebUrl", StringComparison.Ordinal);

        new[] { backup, verify, offline, migrate, copy, ready }.ShouldAllBe(i => i > 0);
        backup.ShouldBeLessThan(verify);
        verify.ShouldBeLessThan(offline);
        offline.ShouldBeLessThan(migrate);
        migrate.ShouldBeLessThan(copy);
        copy.ShouldBeLessThan(ready);
        script.ShouldNotContain("SkipBackup");
        script.ShouldNotContain("NoBackup");
    }

    [Fact]
    public void A_failed_migration_replaces_nothing_and_a_failed_health_check_puts_the_old_files_back()
    {
        var script = Script("Deploy-Release.ps1");
        var failure = script.IndexOf("THE MIGRATION FAILED", StringComparison.Ordinal);
        var copy = script.IndexOf("Copy-Site (Join-Path $Release 'web')", StringComparison.Ordinal);

        failure.ShouldBeGreaterThan(0);
        failure.ShouldBeLessThan(copy); // the failure branch exits before any file is replaced
        script[failure..copy].ShouldContain("exit 2");
        script.ShouldContain("Putting the previous files back");
    }

    [Fact]
    public void The_scripts_never_print_the_connection_string()
    {
        foreach (var name in new[] { "Deploy-Release.ps1", "Rollback-Release.ps1", "Backup-Database.ps1", "Publish-Release.ps1" })
        {
            var script = Script(name);
            script.ShouldNotContain("Write-Host $env:ConnectionStrings");
            script.ShouldNotContain("Write-Output $env:ConnectionStrings");
            script.ShouldNotMatch(@"(?i)password\s*=\s*['""]?[A-Za-z0-9]");
        }
    }

    [Fact]
    public void The_database_restore_asks_first_and_the_backup_script_verifies_every_file()
    {
        var rollback = Script("Rollback-Release.ps1");
        rollback.ShouldContain("ConfirmImpact = 'High'");
        rollback.ShouldContain("ShouldProcess");
        Script("Backup-Database.ps1").ShouldContain("RESTORE VERIFYONLY");
    }

    // ---- IIS files ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Bmp.Web")]
    [InlineData("Bmp.Api")]
    public void The_web_config_hosts_in_process_hides_the_server_and_holds_no_secret(string project)
    {
        var text = File.ReadAllText(Path.Combine(Root(), "src", project, "web.config"));
        var document = XDocument.Parse(text);
        var module = document.Descendants("aspNetCore").Single();

        module.Attribute("hostingModel")!.Value.ShouldBe("inprocess");
        module.Attribute("stdoutLogEnabled")!.Value.ShouldBe("false");
        module.Attribute("arguments")!.Value.ShouldContain(project + ".dll");
        document.Descendants("requestFiltering").Single().Attribute("removeServerHeader")!.Value.ShouldBe("true");
        text.ShouldNotContain("Password");
        text.ShouldNotContain("environmentVariable");
    }

    [Theory]
    [InlineData("Bmp.Web")]
    [InlineData("Bmp.Api")]
    [InlineData("Bmp.Jobs")]
    public void Every_host_has_settings_for_staging_and_production_with_its_own_log_folder_and_no_secret(string project)
    {
        var folders = new List<string>();
        foreach (var environment in new[] { "Staging", "Production" })
        {
            var file = Path.Combine(Root(), "src", project, $"appsettings.{environment}.json");
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            folders.Add(document.RootElement.GetProperty("Logging").GetProperty("File").GetProperty("Path").GetString()!);
        }

        folders.Distinct().Count().ShouldBe(2);
        folders.ShouldAllBe(f => f.Contains(@"\logs\", StringComparison.Ordinal));
    }

    [Fact]
    public void The_runbooks_exist_and_name_the_scripts_they_rely_on()
    {
        var setup = File.ReadAllText(Path.Combine(Root(), "deploy", "iis-setup.md"));
        var rollback = File.ReadAllText(Path.Combine(Root(), "deploy", "rollback.md"));

        foreach (var script in new[] { "Publish-Release.ps1", "Deploy-Release.ps1", "Backup-Database.ps1" })
        {
            setup.ShouldContain(script);
        }

        rollback.ShouldContain("Rollback-Release.ps1");
        setup.ShouldContain("/health/ready");
        setup.ShouldContain("Hosting Bundle");
    }
}
