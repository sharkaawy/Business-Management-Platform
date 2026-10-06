using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "purchasing");

            migrationBuilder.CreateTable(
                name: "PurchaseOrder",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpectedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Subtotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrder", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PurchaseOrder_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_PurchaseOrder_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PurchaseOrder_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseOrder_Supplier_ActivityId_SupplierId",
                        columns: x => new { x.ActivityId, x.SupplierId },
                        principalSchema: "core",
                        principalTable: "Supplier",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseOrder_Warehouse_ActivityId_WarehouseId",
                        columns: x => new { x.ActivityId, x.WarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PurchaseOrderItem",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BaseQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    LineAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ReceivedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrderItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PurchaseOrderItem_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PurchaseOrderItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
                    table.CheckConstraint("CK_PurchaseOrderItem_Received", "[ReceivedQuantity] >= 0 AND [ReceivedQuantity] <= [BaseQuantity]");
                    table.ForeignKey(
                        name: "FK_PurchaseOrderItem_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PurchaseOrderItem_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseOrderItem_PurchaseOrder_ActivityId_OrderId",
                        columns: x => new { x.ActivityId, x.OrderId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrder",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PurchaseOrderItem_Unit_ActivityId_UnitId",
                        columns: x => new { x.ActivityId, x.UnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrder_ActivityId_BranchId",
                schema: "purchasing",
                table: "PurchaseOrder",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrder_ActivityId_Number",
                schema: "purchasing",
                table: "PurchaseOrder",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrder_ActivityId_SupplierId_Status",
                schema: "purchasing",
                table: "PurchaseOrder",
                columns: new[] { "ActivityId", "SupplierId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrder_ActivityId_WarehouseId",
                schema: "purchasing",
                table: "PurchaseOrder",
                columns: new[] { "ActivityId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderItem_ActivityId_OrderId_LineNo",
                schema: "purchasing",
                table: "PurchaseOrderItem",
                columns: new[] { "ActivityId", "OrderId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderItem_ActivityId_ProductId",
                schema: "purchasing",
                table: "PurchaseOrderItem",
                columns: new[] { "ActivityId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderItem_ActivityId_UnitId",
                schema: "purchasing",
                table: "PurchaseOrderItem",
                columns: new[] { "ActivityId", "UnitId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseOrderItem",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "PurchaseOrder",
                schema: "purchasing");
        }
    }
}
