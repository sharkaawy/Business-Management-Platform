using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ActivitySettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivitySettings",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PricesIncludeTax = table.Column<bool>(type: "bit", nullable: false),
                    PricesIncludeTaxLockedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    AllowNegativeStock = table.Column<bool>(type: "bit", nullable: false),
                    AllowSelfApproval = table.Column<bool>(type: "bit", nullable: false),
                    StockCountMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReturnWindowDays = table.Column<int>(type: "int", nullable: true),
                    DefaultPaymentTermDays = table.Column<int>(type: "int", nullable: false),
                    InvoiceFooterText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    InvoiceFooterTextAr = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivitySettings", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ActivitySettings_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ActivitySettings_PaymentTerm", "[DefaultPaymentTermDays] >= 0");
                    table.CheckConstraint("CK_ActivitySettings_ReturnWindow", "[ReturnWindowDays] IS NULL OR [ReturnWindowDays] >= 0");
                    table.ForeignKey(
                        name: "FK_ActivitySettings_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActivitySettings_ActivityId",
                schema: "core",
                table: "ActivitySettings",
                column: "ActivityId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivitySettings",
                schema: "core");
        }
    }
}
