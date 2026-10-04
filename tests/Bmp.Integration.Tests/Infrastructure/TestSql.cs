using Microsoft.Data.SqlClient;

namespace Bmp.Integration.Tests.Infrastructure;

/// <summary>
/// SQL Server for integration tests: <c>BMP_TEST_SQL</c> (CI service container), else the local default
/// instance. Every fixture gets its own throw-away database.
/// </summary>
internal static class TestSql
{
    private const string LocalServer = "Server=.;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True";

    public static string NewDatabase(string prefix)
    {
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BMP_TEST_SQL") ?? LocalServer)
        {
            InitialCatalog = $"BMP_Test_{prefix}_{Guid.NewGuid():N}",
        };
        return builder.ConnectionString;
    }
}
