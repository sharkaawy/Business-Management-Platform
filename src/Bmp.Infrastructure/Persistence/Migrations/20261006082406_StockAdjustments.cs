using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StockAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StockAdjustment",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReasonNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StockCountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    SubmittedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RejectedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockAdjustment", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_StockAdjustment_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_StockAdjustment_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockAdjustment_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockAdjustment_Warehouse_ActivityId_WarehouseId",
                        columns: x => new { x.ActivityId, x.WarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "StockAdjustmentItem",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdjustmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    QuantityDifference = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BaseQuantityDifference = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockAdjustmentItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_StockAdjustmentItem_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_StockAdjustmentItem_Difference", "[QuantityDifference] <> 0 AND [BaseQuantityDifference] <> 0");
                    table.ForeignKey(
                        name: "FK_StockAdjustmentItem_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockAdjustmentItem_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockAdjustmentItem_StockAdjustment_ActivityId_AdjustmentId",
                        columns: x => new { x.ActivityId, x.AdjustmentId },
                        principalSchema: "inventory",
                        principalTable: "StockAdjustment",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StockAdjustmentItem_Unit_ActivityId_UnitId",
                        columns: x => new { x.ActivityId, x.UnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockAdjustmentItem_WarehouseLocation_ActivityId_LocationId",
                        columns: x => new { x.ActivityId, x.LocationId },
                        principalSchema: "core",
                        principalTable: "WarehouseLocation",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustment_ActivityId_BranchId",
                schema: "inventory",
                table: "StockAdjustment",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustment_ActivityId_Number",
                schema: "inventory",
                table: "StockAdjustment",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustment_ActivityId_WarehouseId_Status",
                schema: "inventory",
                table: "StockAdjustment",
                columns: new[] { "ActivityId", "WarehouseId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustmentItem_ActivityId_AdjustmentId_LineNo",
                schema: "inventory",
                table: "StockAdjustmentItem",
                columns: new[] { "ActivityId", "AdjustmentId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustmentItem_ActivityId_LocationId",
                schema: "inventory",
                table: "StockAdjustmentItem",
                columns: new[] { "ActivityId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustmentItem_ActivityId_ProductId",
                schema: "inventory",
                table: "StockAdjustmentItem",
                columns: new[] { "ActivityId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustmentItem_ActivityId_UnitId",
                schema: "inventory",
                table: "StockAdjustmentItem",
                columns: new[] { "ActivityId", "UnitId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StockAdjustmentItem",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StockAdjustment",
                schema: "inventory");
        }
    }
}
