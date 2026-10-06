using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReturnCount",
                schema: "purchasing",
                table: "PurchaseInvoice",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedTotal",
                schema: "purchasing",
                table: "PurchaseInvoice",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "PurchaseReturn",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurchaseInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReturnDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Subtotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreditApplied = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreditUnapplied = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    PostedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseReturn", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PurchaseReturn_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PurchaseReturn_Credit", "[CreditApplied] >= 0 AND [CreditUnapplied] >= 0 AND [CreditApplied] + [CreditUnapplied] = [Total]");
                    table.ForeignKey(
                        name: "FK_PurchaseReturn_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PurchaseReturn_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseReturn_PurchaseInvoice_ActivityId_PurchaseInvoiceId",
                        columns: x => new { x.ActivityId, x.PurchaseInvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseInvoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseReturn_Supplier_ActivityId_SupplierId",
                        columns: x => new { x.ActivityId, x.SupplierId },
                        principalSchema: "core",
                        principalTable: "Supplier",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseReturn_Warehouse_ActivityId_WarehouseId",
                        columns: x => new { x.ActivityId, x.WarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PurchaseReturnItem",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    PurchaseInvoiceItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BaseQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaxType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    TaxRate = table.Column<decimal>(type: "decimal(9,4)", precision: 18, scale: 3, nullable: true),
                    NetAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseReturnItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PurchaseReturnItem_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PurchaseReturnItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
                    table.ForeignKey(
                        name: "FK_PurchaseReturnItem_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PurchaseReturnItem_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseReturnItem_PurchaseInvoiceItem_ActivityId_PurchaseInvoiceItemId",
                        columns: x => new { x.ActivityId, x.PurchaseInvoiceItemId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseInvoiceItem",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseReturnItem_PurchaseReturn_ActivityId_ReturnId",
                        columns: x => new { x.ActivityId, x.ReturnId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseReturn",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PurchaseReturnItem_WarehouseLocation_ActivityId_LocationId",
                        columns: x => new { x.ActivityId, x.LocationId },
                        principalSchema: "core",
                        principalTable: "WarehouseLocation",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturn_ActivityId_BranchId",
                schema: "purchasing",
                table: "PurchaseReturn",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturn_ActivityId_Number",
                schema: "purchasing",
                table: "PurchaseReturn",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturn_ActivityId_PurchaseInvoiceId_Status",
                schema: "purchasing",
                table: "PurchaseReturn",
                columns: new[] { "ActivityId", "PurchaseInvoiceId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturn_ActivityId_SupplierId",
                schema: "purchasing",
                table: "PurchaseReturn",
                columns: new[] { "ActivityId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturn_ActivityId_WarehouseId",
                schema: "purchasing",
                table: "PurchaseReturn",
                columns: new[] { "ActivityId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnItem_ActivityId_LocationId",
                schema: "purchasing",
                table: "PurchaseReturnItem",
                columns: new[] { "ActivityId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnItem_ActivityId_ProductId",
                schema: "purchasing",
                table: "PurchaseReturnItem",
                columns: new[] { "ActivityId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnItem_ActivityId_PurchaseInvoiceItemId",
                schema: "purchasing",
                table: "PurchaseReturnItem",
                columns: new[] { "ActivityId", "PurchaseInvoiceItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnItem_ActivityId_ReturnId_LineNo",
                schema: "purchasing",
                table: "PurchaseReturnItem",
                columns: new[] { "ActivityId", "ReturnId", "LineNo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseReturnItem",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "PurchaseReturn",
                schema: "purchasing");

            migrationBuilder.DropColumn(
                name: "ReturnCount",
                schema: "purchasing",
                table: "PurchaseInvoice");

            migrationBuilder.DropColumn(
                name: "ReturnedTotal",
                schema: "purchasing",
                table: "PurchaseInvoice");
        }
    }
}
