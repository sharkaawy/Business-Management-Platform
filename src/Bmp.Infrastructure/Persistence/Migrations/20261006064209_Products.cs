using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Products : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Product",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sku = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ProductType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BaseUnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaxId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TrackInventory = table.Column<bool>(type: "bit", nullable: false),
                    CostMethod = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReorderLevel = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Product", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Product_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Product_ReorderLevel", "[ReorderLevel] IS NULL OR [ReorderLevel] >= 0");
                    table.CheckConstraint("CK_Product_ServiceNotTracked", "[ProductType] <> 'Service' OR [TrackInventory] = 0");
                    table.ForeignKey(
                        name: "FK_Product_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Product_Category_ActivityId_CategoryId",
                        columns: x => new { x.ActivityId, x.CategoryId },
                        principalSchema: "core",
                        principalTable: "Category",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Product_Tax_ActivityId_TaxId",
                        columns: x => new { x.ActivityId, x.TaxId },
                        principalSchema: "core",
                        principalTable: "Tax",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Product_Unit_ActivityId_BaseUnitId",
                        columns: x => new { x.ActivityId, x.BaseUnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ProductPrice",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    MinPrice = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductPrice", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ProductPrice_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ProductPrice_Amounts", "[Price] >= 0 AND ([MinPrice] IS NULL OR ([MinPrice] >= 0 AND [MinPrice] <= [Price]))");
                    table.ForeignKey(
                        name: "FK_ProductPrice_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductPrice_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductPrice_Unit_ActivityId_UnitId",
                        columns: x => new { x.ActivityId, x.UnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ProductUnit",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 3, nullable: false),
                    Barcode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductUnit", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ProductUnit_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ProductUnit_Factor", "[ConversionFactor] > 0");
                    table.ForeignKey(
                        name: "FK_ProductUnit_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductUnit_Product_ActivityId_ProductId",
                        columns: x => new { x.ActivityId, x.ProductId },
                        principalSchema: "core",
                        principalTable: "Product",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductUnit_Unit_ActivityId_UnitId",
                        columns: x => new { x.ActivityId, x.UnitId },
                        principalSchema: "core",
                        principalTable: "Unit",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Product_ActivityId_BaseUnitId",
                schema: "core",
                table: "Product",
                columns: new[] { "ActivityId", "BaseUnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_Product_ActivityId_CategoryId",
                schema: "core",
                table: "Product",
                columns: new[] { "ActivityId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Product_ActivityId_Sku",
                schema: "core",
                table: "Product",
                columns: new[] { "ActivityId", "Sku" },
                unique: true,
                filter: "[Sku] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Product_ActivityId_TaxId",
                schema: "core",
                table: "Product",
                columns: new[] { "ActivityId", "TaxId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductPrice_ActivityId_ProductId_UnitId",
                schema: "core",
                table: "ProductPrice",
                columns: new[] { "ActivityId", "ProductId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductPrice_ActivityId_UnitId",
                schema: "core",
                table: "ProductPrice",
                columns: new[] { "ActivityId", "UnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnit_ActivityId_Barcode",
                schema: "core",
                table: "ProductUnit",
                columns: new[] { "ActivityId", "Barcode" },
                unique: true,
                filter: "[Barcode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnit_ActivityId_ProductId_UnitId",
                schema: "core",
                table: "ProductUnit",
                columns: new[] { "ActivityId", "ProductId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnit_ActivityId_UnitId",
                schema: "core",
                table: "ProductUnit",
                columns: new[] { "ActivityId", "UnitId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductPrice",
                schema: "core");

            migrationBuilder.DropTable(
                name: "ProductUnit",
                schema: "core");

            migrationBuilder.DropTable(
                name: "Product",
                schema: "core");
        }
    }
}
