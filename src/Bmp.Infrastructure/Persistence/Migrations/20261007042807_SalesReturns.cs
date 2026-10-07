using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalesReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SalesReturn",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SalesInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                    table.PrimaryKey("PK_SalesReturn", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_SalesReturn_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_SalesReturn_Credit", "[CreditApplied] >= 0 AND [CreditUnapplied] >= 0 AND [CreditApplied] + [CreditUnapplied] = [Total]");
                    table.ForeignKey(
                        name: "FK_SalesReturn_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturn_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_SalesReturn_Customer_ActivityId_CustomerId",
                        columns: x => new { x.ActivityId, x.CustomerId },
                        principalSchema: "core",
                        principalTable: "Customer",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_SalesReturn_Invoice_ActivityId_SalesInvoiceId",
                        columns: x => new { x.ActivityId, x.SalesInvoiceId },
                        principalSchema: "sales",
                        principalTable: "Invoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_SalesReturn_Warehouse_ActivityId_WarehouseId",
                        columns: x => new { x.ActivityId, x.WarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "SalesReturnItem",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    SalesInvoiceItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BaseQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Restock = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_SalesReturnItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_SalesReturnItem_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_SalesReturnItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
                    table.ForeignKey(
                        name: "FK_SalesReturnItem_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SalesReturnItem_InvoiceItem_ActivityId_SalesInvoiceItemId",
                        columns: x => new { x.ActivityId, x.SalesInvoiceItemId },
                        principalSchema: "sales",
                        principalTable: "InvoiceItem",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_SalesReturnItem_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_SalesReturnItem_SalesReturn_ActivityId_ReturnId",
                        columns: x => new { x.ActivityId, x.ReturnId },
                        principalSchema: "sales",
                        principalTable: "SalesReturn",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SalesReturnItem_WarehouseLocation_ActivityId_LocationId",
                        columns: x => new { x.ActivityId, x.LocationId },
                        principalSchema: "core",
                        principalTable: "WarehouseLocation",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturn_ActivityId_BranchId",
                schema: "sales",
                table: "SalesReturn",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturn_ActivityId_CustomerId",
                schema: "sales",
                table: "SalesReturn",
                columns: new[] { "ActivityId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturn_ActivityId_Number",
                schema: "sales",
                table: "SalesReturn",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturn_ActivityId_SalesInvoiceId_Status",
                schema: "sales",
                table: "SalesReturn",
                columns: new[] { "ActivityId", "SalesInvoiceId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturn_ActivityId_WarehouseId",
                schema: "sales",
                table: "SalesReturn",
                columns: new[] { "ActivityId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnItem_ActivityId_LocationId",
                schema: "sales",
                table: "SalesReturnItem",
                columns: new[] { "ActivityId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnItem_ActivityId_ProductId",
                schema: "sales",
                table: "SalesReturnItem",
                columns: new[] { "ActivityId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnItem_ActivityId_ReturnId_LineNo",
                schema: "sales",
                table: "SalesReturnItem",
                columns: new[] { "ActivityId", "ReturnId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnItem_ActivityId_SalesInvoiceItemId",
                schema: "sales",
                table: "SalesReturnItem",
                columns: new[] { "ActivityId", "SalesInvoiceItemId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SalesReturnItem",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "SalesReturn",
                schema: "sales");
        }
    }
}
