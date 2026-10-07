using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CreditNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AdjustedTotal",
                schema: "sales",
                table: "Invoice",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "CreditMovements",
                schema: "core",
                table: "Customer",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CreditNote",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    DisplayNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SalesInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SalesReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Subtotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxTotal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreditApplied = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreditUnapplied = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    IssuedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditNote", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_CreditNote_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_CreditNote_AdjustmentNeedsReason", "[Kind] <> 'PriceAdjustment' OR [Reason] IS NOT NULL");
                    table.CheckConstraint("CK_CreditNote_Credit", "[CreditApplied] >= 0 AND [CreditUnapplied] >= 0 AND [CreditApplied] + [CreditUnapplied] = [Total]");
                    table.CheckConstraint("CK_CreditNote_Total", "[Total] > 0 AND [Total] = [Subtotal] + [TaxTotal]");
                    table.ForeignKey(
                        name: "FK_CreditNote_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CreditNote_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_CreditNote_Customer_ActivityId_CustomerId",
                        columns: x => new { x.ActivityId, x.CustomerId },
                        principalSchema: "core",
                        principalTable: "Customer",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_CreditNote_Invoice_ActivityId_SalesInvoiceId",
                        columns: x => new { x.ActivityId, x.SalesInvoiceId },
                        principalSchema: "sales",
                        principalTable: "Invoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_CreditNote_SalesReturn_ActivityId_SalesReturnId",
                        columns: x => new { x.ActivityId, x.SalesReturnId },
                        principalSchema: "sales",
                        principalTable: "SalesReturn",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "CustomerCreditEntry",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreditNoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SalesInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCreditEntry", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_CustomerCreditEntry_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_CustomerCreditEntry_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_CustomerCreditEntry_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CustomerCreditEntry_CreditNote_ActivityId_CreditNoteId",
                        columns: x => new { x.ActivityId, x.CreditNoteId },
                        principalSchema: "sales",
                        principalTable: "CreditNote",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_CustomerCreditEntry_Customer_ActivityId_CustomerId",
                        columns: x => new { x.ActivityId, x.CustomerId },
                        principalSchema: "core",
                        principalTable: "Customer",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_CustomerCreditEntry_Invoice_ActivityId_SalesInvoiceId",
                        columns: x => new { x.ActivityId, x.SalesInvoiceId },
                        principalSchema: "sales",
                        principalTable: "Invoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_CreditNote_ActivityId_BranchId",
                schema: "sales",
                table: "CreditNote",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditNote_ActivityId_CustomerId",
                schema: "sales",
                table: "CreditNote",
                columns: new[] { "ActivityId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditNote_ActivityId_Number",
                schema: "sales",
                table: "CreditNote",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditNote_ActivityId_SalesInvoiceId",
                schema: "sales",
                table: "CreditNote",
                columns: new[] { "ActivityId", "SalesInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditNote_ActivityId_SalesReturnId",
                schema: "sales",
                table: "CreditNote",
                columns: new[] { "ActivityId", "SalesReturnId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCreditEntry_ActivityId_CreditNoteId",
                schema: "sales",
                table: "CustomerCreditEntry",
                columns: new[] { "ActivityId", "CreditNoteId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCreditEntry_ActivityId_CustomerId",
                schema: "sales",
                table: "CustomerCreditEntry",
                columns: new[] { "ActivityId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCreditEntry_ActivityId_SalesInvoiceId",
                schema: "sales",
                table: "CustomerCreditEntry",
                columns: new[] { "ActivityId", "SalesInvoiceId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerCreditEntry",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "CreditNote",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "AdjustedTotal",
                schema: "sales",
                table: "Invoice");

            migrationBuilder.DropColumn(
                name: "CreditMovements",
                schema: "core",
                table: "Customer");
        }
    }
}
