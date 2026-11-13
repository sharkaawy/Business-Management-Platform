using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceExemptionReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TaxExemptionReasonId",
                schema: "sales",
                table: "InvoiceItem",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxExemptionReasonText",
                schema: "sales",
                table: "InvoiceItem",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxExemptionReasonTextAr",
                schema: "sales",
                table: "InvoiceItem",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceItem_ActivityId_TaxExemptionReasonId",
                schema: "sales",
                table: "InvoiceItem",
                columns: new[] { "ActivityId", "TaxExemptionReasonId" });

            // TAX-3. Exempt lines issued before this rule have no reason and are never rewritten (INV-4). They get an empty
            // text, which the constraint accepts and the print skips; every line issued from now on carries the reason's id.
            migrationBuilder.Sql("EXEC(N'UPDATE [sales].[InvoiceItem] SET [TaxExemptionReasonText] = N'''' WHERE [TaxType] = ''Exempt'' AND [TaxExemptionReasonId] IS NULL;');"); // EXEC: the column is new in this batch when the script is run as a file

            migrationBuilder.AddCheckConstraint(
                name: "CK_InvoiceItem_ExemptReason",
                schema: "sales",
                table: "InvoiceItem",
                sql: "[TaxType] <> 'Exempt' OR [TaxExemptionReasonId] IS NOT NULL OR [TaxExemptionReasonText] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceItem_TaxExemptionReason_ActivityId_TaxExemptionReasonId",
                schema: "sales",
                table: "InvoiceItem",
                columns: new[] { "ActivityId", "TaxExemptionReasonId" },
                principalSchema: "core",
                principalTable: "TaxExemptionReason",
                principalColumns: new[] { "ActivityId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceItem_TaxExemptionReason_ActivityId_TaxExemptionReasonId",
                schema: "sales",
                table: "InvoiceItem");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceItem_ActivityId_TaxExemptionReasonId",
                schema: "sales",
                table: "InvoiceItem");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InvoiceItem_ExemptReason",
                schema: "sales",
                table: "InvoiceItem");

            migrationBuilder.DropColumn(
                name: "TaxExemptionReasonId",
                schema: "sales",
                table: "InvoiceItem");

            migrationBuilder.DropColumn(
                name: "TaxExemptionReasonText",
                schema: "sales",
                table: "InvoiceItem");

            migrationBuilder.DropColumn(
                name: "TaxExemptionReasonTextAr",
                schema: "sales",
                table: "InvoiceItem");
        }
    }
}
