using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Payments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finance");

            migrationBuilder.CreateTable(
                name: "FinancialAccount",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BankName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AccountNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Iban = table.Column<string>(type: "nvarchar(34)", maxLength: 34, nullable: true),
                    OpeningBalance = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CurrentBalance = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancialAccount", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_FinancialAccount_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_FinancialAccount_BankDetails", "[AccountType] <> 'Bank' OR ([BankName] IS NOT NULL AND [AccountNumber] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_FinancialAccount_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FinancialAccount_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "AccountTransaction",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FinancialAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Direction = table.Column<short>(type: "smallint", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransactionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountTransaction", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_AccountTransaction_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_AccountTransaction_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_AccountTransaction_Direction", "[Direction] IN (1, -1)");
                    table.ForeignKey(
                        name: "FK_AccountTransaction_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccountTransaction_FinancialAccount_ActivityId_FinancialAccountId",
                        columns: x => new { x.ActivityId, x.FinancialAccountId },
                        principalSchema: "finance",
                        principalTable: "FinancialAccount",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Payment",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    DisplayNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    PaymentType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    MethodKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PartyType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FinancialAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    AllocatedAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RefundedAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ChequeNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ChequeDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payment", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Payment_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Payment_Account", "[FinancialAccountId] IS NOT NULL OR [Status] IN ('Pending','Failed','Cancelled')");
                    table.CheckConstraint("CK_Payment_Allocated", "[AllocatedAmount] >= 0 AND [AllocatedAmount] <= [Amount]");
                    table.CheckConstraint("CK_Payment_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_Payment_Cheque", "[MethodKind] <> 'Cheque' OR ([ChequeNumber] IS NOT NULL AND [ChequeDueDate] IS NOT NULL)");
                    table.CheckConstraint("CK_Payment_ChequeWaits", "[MethodKind] <> 'Cheque' OR [Status] <> 'Pending' OR [AllocatedAmount] = 0");
                    table.CheckConstraint("CK_Payment_Direction", "[PaymentType] = 'Disbursement' OR [PartyType] = 'Customer'");
                    table.CheckConstraint("CK_Payment_Party", "([PartyType] = 'Customer' AND [CustomerId] IS NOT NULL AND [SupplierId] IS NULL) OR ([PartyType] = 'Supplier' AND [SupplierId] IS NOT NULL AND [CustomerId] IS NULL)");
                    table.CheckConstraint("CK_Payment_Refunded", "[RefundedAmount] >= 0 AND [RefundedAmount] <= [Amount]");
                    table.ForeignKey(
                        name: "FK_Payment_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Payment_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Payment_Customer_ActivityId_CustomerId",
                        columns: x => new { x.ActivityId, x.CustomerId },
                        principalSchema: "core",
                        principalTable: "Customer",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Payment_FinancialAccount_ActivityId_FinancialAccountId",
                        columns: x => new { x.ActivityId, x.FinancialAccountId },
                        principalSchema: "finance",
                        principalTable: "FinancialAccount",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Payment_Supplier_ActivityId_SupplierId",
                        columns: x => new { x.ActivityId, x.SupplierId },
                        principalSchema: "core",
                        principalTable: "Supplier",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PaymentAllocation",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SalesInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PurchaseInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ReversalOfAllocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AllocatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentAllocation", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PaymentAllocation_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PaymentAllocation_Amount", "[Amount] <> 0");
                    table.CheckConstraint("CK_PaymentAllocation_Target", "([TargetType] = 'SalesInvoice' AND [SalesInvoiceId] IS NOT NULL AND [PurchaseInvoiceId] IS NULL) OR ([TargetType] = 'PurchaseInvoice' AND [PurchaseInvoiceId] IS NOT NULL AND [SalesInvoiceId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_Invoice_ActivityId_SalesInvoiceId",
                        columns: x => new { x.ActivityId, x.SalesInvoiceId },
                        principalSchema: "sales",
                        principalTable: "Invoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_PaymentAllocation_ActivityId_ReversalOfAllocationId",
                        columns: x => new { x.ActivityId, x.ReversalOfAllocationId },
                        principalSchema: "finance",
                        principalTable: "PaymentAllocation",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_Payment_ActivityId_PaymentId",
                        columns: x => new { x.ActivityId, x.PaymentId },
                        principalSchema: "finance",
                        principalTable: "Payment",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PaymentAllocation_PurchaseInvoice_ActivityId_PurchaseInvoiceId",
                        columns: x => new { x.ActivityId, x.PurchaseInvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseInvoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountTransaction_ActivityId_FinancialAccountId_TransactionDate",
                schema: "finance",
                table: "AccountTransaction",
                columns: new[] { "ActivityId", "FinancialAccountId", "TransactionDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountTransaction_ActivityId_SourceType_SourceId",
                schema: "finance",
                table: "AccountTransaction",
                columns: new[] { "ActivityId", "SourceType", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialAccount_ActivityId_BranchId",
                schema: "finance",
                table: "FinancialAccount",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialAccount_ActivityId_Code",
                schema: "finance",
                table: "FinancialAccount",
                columns: new[] { "ActivityId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ActivityId_BranchId",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ActivityId_CustomerId_Status",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "CustomerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ActivityId_FinancialAccountId_PaymentDate",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "FinancialAccountId", "PaymentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ActivityId_Number",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payment_ActivityId_SupplierId_Status",
                schema: "finance",
                table: "Payment",
                columns: new[] { "ActivityId", "SupplierId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_ActivityId_PaymentId",
                schema: "finance",
                table: "PaymentAllocation",
                columns: new[] { "ActivityId", "PaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_ActivityId_PurchaseInvoiceId",
                schema: "finance",
                table: "PaymentAllocation",
                columns: new[] { "ActivityId", "PurchaseInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_ActivityId_ReversalOfAllocationId",
                schema: "finance",
                table: "PaymentAllocation",
                columns: new[] { "ActivityId", "ReversalOfAllocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_ActivityId_SalesInvoiceId",
                schema: "finance",
                table: "PaymentAllocation",
                columns: new[] { "ActivityId", "SalesInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocation_ReversalOfAllocationId",
                schema: "finance",
                table: "PaymentAllocation",
                column: "ReversalOfAllocationId",
                unique: true,
                filter: "[ReversalOfAllocationId] IS NOT NULL");

            // The cash book and the allocations are append-only. Raw SQL because EF cannot express a trigger (Architecture §14).
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [finance].[TR_AccountTransaction_AppendOnly] ON [finance].[AccountTransaction]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51004, 'Account transactions are append-only. Post a reversing transaction instead.', 1;
                END
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [finance].[TR_PaymentAllocation_AppendOnly] ON [finance].[PaymentAllocation]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51005, 'Payment allocations are append-only (PAY-6). Add a reversing allocation instead.', 1;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [finance].[TR_AccountTransaction_AppendOnly]");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [finance].[TR_PaymentAllocation_AppendOnly]");

            migrationBuilder.DropTable(
                name: "AccountTransaction",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PaymentAllocation",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "Payment",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "FinancialAccount",
                schema: "finance");
        }
    }
}
