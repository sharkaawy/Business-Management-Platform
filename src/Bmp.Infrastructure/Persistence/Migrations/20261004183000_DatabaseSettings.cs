using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database-level settings, alone in their own migration because they need exclusive access and cannot
    /// run inside a transaction. Must run before any table exists: columns take the collation at creation.
    /// EF applies <c>UseCollation</c> only when it creates the database itself, so existing databases get it here.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261004183000_DatabaseSettings")]
    public partial class DatabaseSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $"ALTER DATABASE CURRENT COLLATE {AppDbContext.DatabaseCollation};",
                suppressTransaction: true);

            // AR-26: readers never block writers.
            migrationBuilder.Sql(
                "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;",
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT OFF WITH ROLLBACK IMMEDIATE;",
                suppressTransaction: true);
        }
    }
}
