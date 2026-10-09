using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BranchScopeAndOwnerOnlyOpening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Inventory.OpeningBalance", "Manager" });

            // Existing Activities hold their own copy of the Manager role: take the permission from it too, and bump the permission version of those members so no cached set outlives this
            migrationBuilder.Sql(@"UPDATE m SET m.PermissionVersion = m.PermissionVersion + 1
                FROM platform.ActivityMembership m
                JOIN platform.ActivityMembershipRole amr ON amr.ActivityId = m.ActivityId AND amr.MembershipId = m.Id AND amr.RemovedAtUtc IS NULL
                JOIN platform.Role r ON r.ActivityId = amr.ActivityId AND r.Id = amr.RoleId AND r.SystemRoleKey = 'Manager'
                JOIN platform.RolePermission rp ON rp.RoleId = r.Id AND rp.PermissionCode = 'Inventory.OpeningBalance'");
            migrationBuilder.Sql(@"DELETE rp FROM platform.RolePermission rp
                JOIN platform.Role r ON r.Id = rp.RoleId AND r.SystemRoleKey = 'Manager'
                WHERE rp.PermissionCode = 'Inventory.OpeningBalance'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                columns: new[] { "PermissionCode", "TemplateKey" },
                values: new object[] { "Inventory.OpeningBalance", "Manager" });
        }
    }
}
