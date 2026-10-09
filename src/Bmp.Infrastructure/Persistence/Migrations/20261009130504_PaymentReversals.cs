using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaymentReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_Direction",
                schema: "finance",
                table: "Payment");

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                schema: "finance",
                table: "Payment",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RefundOfPaymentId",
                schema: "finance",
                table: "Payment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ActivityId_RefundOfPaymentId",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "RefundOfPaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_RefundOfPaymentId",
                schema: "finance",
                table: "Payment",
                column: "RefundOfPaymentId",
                filter: "[RefundOfPaymentId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_Direction",
                schema: "finance",
                table: "Payment",
                sql: "[PaymentType] = 'Disbursement' OR [PartyType] = 'Customer' OR [RefundOfPaymentId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_Reason",
                schema: "finance",
                table: "Payment",
                sql: "([RefundOfPaymentId] IS NULL AND [Status] <> 'Voided') OR [Reason] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_Settled",
                schema: "finance",
                table: "Payment",
                sql: "[AllocatedAmount] + [RefundedAmount] <= [Amount]");

            migrationBuilder.AddForeignKey(
                name: "FK_Payment_Payment_ActivityId_RefundOfPaymentId",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "RefundOfPaymentId" },
                principalSchema: "finance",
                principalTable: "Payment",
                principalColumns: new[] { "ActivityId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payment_Payment_ActivityId_RefundOfPaymentId",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropIndex(
                name: "IX_Payment_ActivityId_RefundOfPaymentId",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropIndex(
                name: "IX_Payment_RefundOfPaymentId",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_Direction",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_Reason",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payment_Settled",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropColumn(
                name: "Reason",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropColumn(
                name: "RefundOfPaymentId",
                schema: "finance",
                table: "Payment");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payment_Direction",
                schema: "finance",
                table: "Payment",
                sql: "[PaymentType] = 'Disbursement' OR [PartyType] = 'Customer'");
        }
    }
}
