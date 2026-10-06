using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurchaseInvoice",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Series = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: true),
                    DisplayNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierInvoiceNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SupplierInvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PurchaseOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    SupplierName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SupplierTaxNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SupplierAddress = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    PricesIncludeTax = table.Column<bool>(type: "bit", nullable: false),
                    Subtotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    DiscountTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxableTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ZeroRatedTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ExemptTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreditedAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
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
                    table.PrimaryKey("PK_PurchaseInvoice", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PurchaseInvoice_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PurchaseInvoice_Due", "[DueDate] >= [InvoiceDate]");
                    table.CheckConstraint("CK_PurchaseInvoice_PostedHasNumber", "[Status] <> 'Posted' OR ([Number] IS NOT NULL AND [DisplayNumber] IS NOT NULL)");
                    table.CheckConstraint("CK_PurchaseInvoice_Settled", "[PaidAmount] >= 0 AND [CreditedAmount] >= 0 AND [PaidAmount] + [CreditedAmount] <= [Total]");
                    table.ForeignKey(
                        name: "FK_PurchaseInvoice_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PurchaseInvoice_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoice_PurchaseOrder_ActivityId_PurchaseOrderId",
                        columns: x => new { x.ActivityId, x.PurchaseOrderId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrder",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoice_Supplier_ActivityId_SupplierId",
                        columns: x => new { x.ActivityId, x.SupplierId },
                        principalSchema: "core",
                        principalTable: "Supplier",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoice_Warehouse_ActivityId_WarehouseId",
                        columns: x => new { x.ActivityId, x.WarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PurchaseInvoiceItem",
                schema: "purchasing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurchaseInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    BaseQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PurchaseOrderItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaxType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    TaxRate = table.Column<decimal>(type: "decimal(9,4)", precision: 18, scale: 3, nullable: true),
                    GrossAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    NetAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    StockUnitCost = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    ReturnedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoiceItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PurchaseInvoiceItem_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PurchaseInvoiceItem_Discount", "[DiscountAmount] >= 0 AND [DiscountAmount] <= [GrossAmount]");
                    table.CheckConstraint("CK_PurchaseInvoiceItem_Quantity", "[Quantity] > 0 AND [BaseQuantity] > 0");
                    table.CheckConstraint("CK_PurchaseInvoiceItem_Returned", "[ReturnedQuantity] >= 0 AND [ReturnedQuantity] <= [BaseQuantity]");
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_PurchaseInvoice_ActivityId_PurchaseInvoiceId",
                        columns: x => new { x.ActivityId, x.PurchaseInvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseInvoice",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_PurchaseOrderItem_ActivityId_PurchaseOrderItemId",
                        columns: x => new { x.ActivityId, x.PurchaseOrderItemId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrderItem",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_Tax_ActivityId_TaxId",
                        columns: x => new { x.ActivityId, x.TaxId },
                        principalSchema: "core",
                        principalTable: "Tax",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_Unit_ActivityId_UnitId",
                        columns: x => new { x.ActivityId, x.UnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceItem_Warehouse_ActivityId_WarehouseId",
                        columns: x => new { x.ActivityId, x.WarehouseId },
                        principalSchema: "core",
                        principalTable: "Warehouse",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoice_ActivityId_BranchId_Series_Number",
                schema: "purchasing",
                table: "PurchaseInvoice",
                columns: new[] { "ActivityId", "BranchId", "Series", "Number" },
                unique: true,
                filter: "[Number] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoice_ActivityId_PurchaseOrderId",
                schema: "purchasing",
                table: "PurchaseInvoice",
                columns: new[] { "ActivityId", "PurchaseOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoice_ActivityId_Status_InvoiceDate",
                schema: "purchasing",
                table: "PurchaseInvoice",
                columns: new[] { "ActivityId", "Status", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoice_ActivityId_SupplierId_SupplierInvoiceNumber",
                schema: "purchasing",
                table: "PurchaseInvoice",
                columns: new[] { "ActivityId", "SupplierId", "SupplierInvoiceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoice_ActivityId_WarehouseId",
                schema: "purchasing",
                table: "PurchaseInvoice",
                columns: new[] { "ActivityId", "WarehouseId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItem_ActivityId_ProductId",
                schema: "purchasing",
                table: "PurchaseInvoiceItem",
                columns: new[] { "ActivityId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItem_ActivityId_PurchaseInvoiceId_LineNo",
                schema: "purchasing",
                table: "PurchaseInvoiceItem",
                columns: new[] { "ActivityId", "PurchaseInvoiceId", "LineNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItem_ActivityId_PurchaseOrderItemId",
                schema: "purchasing",
                table: "PurchaseInvoiceItem",
                columns: new[] { "ActivityId", "PurchaseOrderItemId" },
                filter: "[PurchaseOrderItemId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItem_ActivityId_TaxId",
                schema: "purchasing",
                table: "PurchaseInvoiceItem",
                columns: new[] { "ActivityId", "TaxId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItem_ActivityId_UnitId",
                schema: "purchasing",
                table: "PurchaseInvoiceItem",
                columns: new[] { "ActivityId", "UnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceItem_ActivityId_WarehouseId",
                schema: "purchasing",
                table: "PurchaseInvoiceItem",
                columns: new[] { "ActivityId", "WarehouseId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PurchaseInvoiceItem",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "PurchaseInvoice",
                schema: "purchasing");
        }
    }
}
