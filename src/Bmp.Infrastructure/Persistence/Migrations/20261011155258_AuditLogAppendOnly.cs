using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuditLogAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // AUD-1: the audit log is append-only. Raw SQL because EF cannot express a trigger (Architecture Â§14).
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [audit].[TR_AuditLog_AppendOnly] ON [audit].[AuditLog]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51004, 'The audit log is append-only (AUD-1).', 1;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [audit].[TR_AuditLog_AppendOnly]");
        }
    }
}
