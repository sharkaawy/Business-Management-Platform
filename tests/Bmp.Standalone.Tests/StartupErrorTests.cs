namespace Bmp.Standalone.Tests;

/// <summary>A service has no console, so the reason the database could not be prepared has to be written where the person installing can read it.</summary>
public sealed class StartupErrorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bmp-startup-error-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string Report(string message)
    {
        var originalError = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            StandaloneHost.ReportDatabaseFailure(new InvalidOperationException(message), _directory);
        }
        finally
        {
            Console.SetError(originalError);
        }

        return File.ReadAllText(Path.Combine(_directory, "startup-error.txt"));
    }

    [Fact]
    public void An_existing_database_the_service_cannot_open_says_what_to_grant()
    {
        var text = Report("Database 'BMP_Demo' already exists. Choose a different database name.");

        text.ShouldContain("BMP_Demo");
        text.ShouldContain(@"CREATE USER [NT AUTHORITY\SYSTEM]");
        text.ShouldContain("db_owner");
        text.ShouldContain("another database name");
    }

    [Fact]
    public void A_refused_login_and_an_unreachable_server_each_get_their_own_advice()
    {
        Report("Login failed for user 'NT AUTHORITY\\SYSTEM'.").ShouldContain("dbcreator");
        Report("A network-related or instance-specific error occurred while establishing a connection to SQL Server.").ShouldContain(@".\SQLEXPRESS");
    }

    [Fact]
    public void A_start_that_works_removes_the_old_reason()
    {
        Report("Database 'BMP_Demo' already exists.");
        File.Exists(Path.Combine(_directory, "startup-error.txt")).ShouldBeTrue();

        StandaloneHost.ClearStartupError(_directory);

        File.Exists(Path.Combine(_directory, "startup-error.txt")).ShouldBeFalse();
    }
}
