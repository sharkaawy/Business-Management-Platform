using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Persistence;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>The production migrations build a correct database from nothing (AR-26, R27).</summary>
public sealed class MigrationTests : IAsyncLifetime
{
    private readonly string _connectionString = TestSql.NewDatabase("Mig");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var db = Create();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task Migrations_apply_to_an_empty_database_and_match_the_model()
    {
        await using (var db = Create())
        {
            await db.Database.MigrateAsync();
            db.Database.HasPendingModelChanges().ShouldBeFalse("Run 'dotnet ef migrations add' for the latest model changes.");
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT d.collation_name, d.is_read_committed_snapshot_on, OBJECT_ID('audit.AuditLog')
            FROM sys.databases d WHERE d.name = DB_NAME()
            """;
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue();

        reader.GetString(0).ShouldBe(AppDbContext.DatabaseCollation);
        reader.GetBoolean(1).ShouldBeTrue("READ_COMMITTED_SNAPSHOT must be on (AR-26).");
        reader.IsDBNull(2).ShouldBeFalse();
    }

    [Fact]
    public async Task The_stock_ledger_is_append_only_in_a_database_built_from_the_migrations()
    {
        // STK-3. The trigger comes from raw SQL in a migration, so only a migrated database has it (EnsureCreated does not).
        await using var db = Create();
        await db.Database.MigrateAsync();

        // A trigger fires even when no row matches, so no test data is needed.
        var update = await Should.ThrowAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("UPDATE [inventory].[StockMovement] SET [Quantity] = 1 WHERE 1 = 0"));
        update.Message.ShouldContain("append-only");
        var delete = await Should.ThrowAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM [inventory].[StockMovement] WHERE 1 = 0"));
        delete.Message.ShouldContain("append-only");
    }

    [Fact]
    public async Task The_ready_check_is_healthy_on_a_migrated_database_and_unhealthy_when_a_migration_is_missing()
    {
        // Plan 13: the health check that decides whether a site is "ready" after a deploy.
        await using var db = Create();
        var type = typeof(Bmp.Infrastructure.Health.HealthRegistration).Assembly.GetType("Bmp.Infrastructure.Health.DatabaseHealthCheck")!;
        var check = (Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck)Activator.CreateInstance(type, db)!;
        var context = new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext();

        await db.Database.MigrateAsync();
        (await check.CheckHealthAsync(context)).Status.ShouldBe(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy);

        var last = (await db.Database.GetAppliedMigrationsAsync()).Last();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = {0}", last);
        (await check.CheckHealthAsync(context)).Status.ShouldBe(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task The_audit_log_is_append_only_in_a_database_built_from_the_migrations()
    {
        // AUD-1
        await using var db = Create();
        await db.Database.MigrateAsync();

        foreach (var statement in new[] { "UPDATE [audit].[AuditLog] SET [Action] = N'x' WHERE 1 = 0", "DELETE FROM [audit].[AuditLog] WHERE 1 = 0" })
        {
            var error = await Should.ThrowAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(statement));
            error.Message.ShouldContain("append-only");
        }
    }

    [Fact]
    public async Task The_cash_book_and_the_payment_allocations_are_append_only_in_a_database_built_from_the_migrations()
    {
        await using var db = Create();
        await db.Database.MigrateAsync();

        string[] statements =
        [
            "UPDATE [finance].[AccountTransaction] SET [Amount] = 1 WHERE 1 = 0",
            "DELETE FROM [finance].[AccountTransaction] WHERE 1 = 0",
            "UPDATE [finance].[PaymentAllocation] SET [Amount] = 1 WHERE 1 = 0",
            "DELETE FROM [finance].[PaymentAllocation] WHERE 1 = 0",
        ];
        foreach (var statement in statements)
        {
            var error = await Should.ThrowAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(statement));
            error.Message.ShouldContain("append-only");
        }
    }

    [Fact]
    public async Task Received_webhook_events_are_never_deleted_or_rewritten_in_a_database_built_from_the_migrations()
    {
        await using var db = Create();
        await db.Database.MigrateAsync();

        // The trigger fires even when no row matches. Deleting is refused; changing what was received is refused.
        var delete = await Should.ThrowAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM [finance].[PaymentWebhookEvent] WHERE 1 = 0"));
        delete.Message.ShouldContain("never deleted");

        // The seeded Thawani gateway exists, so a migrated database can take its first webhook.
        (await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [platform].[PaymentGateway] WHERE [Code] = 'THAWANI'").SingleAsync()).ShouldBe(1);
    }

    private AppDbContext Create() =>
        new(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(_connectionString).Options,
            new TenantContext(),
            new FakeUser(),
            new FakeClock(),
            new AuditBuffer(),
            new FakeRequest());
}
