using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StockTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StockTransfer",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceWarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DestinationWarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TransferDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    PostedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReversalOfTransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransfer", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_StockTransfer_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_StockTransfer_Warehouses", "[SourceWarehouseId] <> [DestinationWarehouseId]");
                    table.ForeignKey(
                        name: "FK_StockTransfer_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockTransfer_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockTransfer_StockTransfer_ActivityId_ReversalOfTransferId",
                        columns: x => new { x.ActivityId, x.ReversalOfTransferId },
                        principalSchema: "inventory",
                        principalTable: "StockTransfer",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockTransfer_Warehouse_ActivityId_DestinationWarehouseId",
                        columns: x => new { x.ActivityId, x.DestinationWarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockTransfer_Warehouse_ActivityId_SourceWarehouseId",
                        columns: x => new { x.ActivityId, x.SourceWarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "StockTransferItem",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BaseQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SourceLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DestinationLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UnitCost = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransferItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_StockTransferItem_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_StockTransferItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
                    table.ForeignKey(
                        name: "FK_StockTransferItem_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StockTransferItem_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockTransferItem_StockTransfer_ActivityId_TransferId",
                        columns: x => new { x.ActivityId, x.TransferId },
                        principalSchema: "inventory",
                        principalTable: "StockTransfer",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StockTransferItem_Unit_ActivityId_UnitId",
                        columns: x => new { x.ActivityId, x.UnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockTransferItem_WarehouseLocation_ActivityId_DestinationLocationId",
                        columns: x => new { x.ActivityId, x.DestinationLocationId },
                        principalSchema: "core",
                        principalTable: "WarehouseLocation",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_StockTransferItem_WarehouseLocation_ActivityId_SourceLocationId",
                        columns: x => new { x.ActivityId, x.SourceLocationId },
                        principalSchema: "core",
                        principalTable: "WarehouseLocation",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ActivityId_BranchId",
                schema: "inventory",
                table: "StockTransfer",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ActivityId_DestinationWarehouseId",
                schema: "inventory",
                table: "StockTransfer",
                columns: new[] { "ActivityId", "DestinationWarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ActivityId_Number",
                schema: "inventory",
                table: "StockTransfer",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ActivityId_ReversalOfTransferId",
                schema: "inventory",
                table: "StockTransfer",
                columns: new[] { "ActivityId", "ReversalOfTransferId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ActivityId_SourceWarehouseId",
                schema: "inventory",
                table: "StockTransfer",
                columns: new[] { "ActivityId", "SourceWarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ActivityId_Status",
                schema: "inventory",
                table: "StockTransfer",
                columns: new[] { "ActivityId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfer_ReversalOfTransferId",
                schema: "inventory",
                table: "StockTransfer",
                column: "ReversalOfTransferId",
                unique: true,
                filter: "[ReversalOfTransferId] IS NOT NULL AND [Status] <> 'Cancelled'");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferItem_ActivityId_DestinationLocationId",
                schema: "inventory",
                table: "StockTransferItem",
                columns: new[] { "ActivityId", "DestinationLocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferItem_ActivityId_ProductId",
                schema: "inventory",
                table: "StockTransferItem",
                columns: new[] { "ActivityId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferItem_ActivityId_SourceLocationId",
                schema: "inventory",
                table: "StockTransferItem",
                columns: new[] { "ActivityId", "SourceLocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferItem_ActivityId_TransferId_LineNo",
                schema: "inventory",
                table: "StockTransferItem",
                columns: new[] { "ActivityId", "TransferId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferItem_ActivityId_UnitId",
                schema: "inventory",
                table: "StockTransferItem",
                columns: new[] { "ActivityId", "UnitId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StockTransferItem",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "StockTransfer",
                schema: "inventory");
        }
    }
}
