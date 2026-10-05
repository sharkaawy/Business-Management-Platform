using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SubscriptionAndLimitOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivityLimitOverride",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Value = table.Column<long>(type: "bigint", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityLimitOverride", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ActivityLimitOverride_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ActivityLimitOverride_Value", "[Value] IS NULL OR [Value] >= -1");
                    table.ForeignKey(
                        name: "FK_ActivityLimitOverride_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ActivityLimitOverride_LimitDefinition_LimitKey",
                        column: x => x.LimitKey,
                        principalSchema: "platform",
                        principalTable: "LimitDefinition",
                        principalColumn: "Key");
                });

            migrationBuilder.CreateTable(
                name: "Subscription",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StartAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    EndAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    GraceEndsAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    AutoRenew = table.Column<bool>(type: "bit", nullable: false),
                    PendingPlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ExpiredAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscription", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Subscription_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Subscription_Period", "[EndAtUtc] > [StartAtUtc]");
                    table.ForeignKey(
                        name: "FK_Subscription_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Subscription_Plan_PendingPlanId",
                        column: x => x.PendingPlanId,
                        principalSchema: "platform",
                        principalTable: "Plan",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Subscription_Plan_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "platform",
                        principalTable: "Plan",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLimitOverride_ActivityId_LimitKey",
                schema: "platform",
                table: "ActivityLimitOverride",
                columns: new[] { "ActivityId", "LimitKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLimitOverride_LimitKey",
                schema: "platform",
                table: "ActivityLimitOverride",
                column: "LimitKey");

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_ActivityId",
                schema: "platform",
                table: "Subscription",
                column: "ActivityId",
                unique: true,
                filter: "[Status] IN ('Trial','Active','GracePeriod')");

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_PendingPlanId",
                schema: "platform",
                table: "Subscription",
                column: "PendingPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_Subscription_PlanId",
                schema: "platform",
                table: "Subscription",
                column: "PlanId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivityLimitOverride",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Subscription",
                schema: "platform");
        }
    }
}
