using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExpensesAndIncome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExpenseCategory",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseCategory", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ExpenseCategory_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_ExpenseCategory_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "IncomeCategory",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncomeCategory", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_IncomeCategory_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_IncomeCategory_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Expense",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: true),
                    DisplayNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FinancialAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NetAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaxType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    TaxRate = table.Column<decimal>(type: "decimal(9,4)", precision: 18, scale: 3, nullable: true),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    VoidReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    VoidedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Expense", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Expense_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Expense_Amounts", "[NetAmount] > 0 AND [TaxAmount] >= 0 AND [Total] = [NetAmount] + [TaxAmount]");
                    table.CheckConstraint("CK_Expense_PostedHasNumber", "[Status] = 'Draft' OR ([Number] IS NOT NULL AND [DisplayNumber] IS NOT NULL)");
                    table.CheckConstraint("CK_Expense_VoidNeedsReason", "[Status] <> 'Voided' OR ([VoidReason] IS NOT NULL AND [VoidedAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Expense_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Expense_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Expense_ExpenseCategory_ActivityId_CategoryId",
                        columns: x => new { x.ActivityId, x.CategoryId },
                        principalSchema: "finance",
                        principalTable: "ExpenseCategory",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Expense_FinancialAccount_ActivityId_FinancialAccountId",
                        columns: x => new { x.ActivityId, x.FinancialAccountId },
                        principalSchema: "finance",
                        principalTable: "FinancialAccount",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Expense_Supplier_ActivityId_SupplierId",
                        columns: x => new { x.ActivityId, x.SupplierId },
                        principalSchema: "core",
                        principalTable: "Supplier",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Expense_Tax_ActivityId_TaxId",
                        columns: x => new { x.ActivityId, x.TaxId },
                        principalSchema: "core",
                        principalTable: "Tax",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Income",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: true),
                    DisplayNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FinancialAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NetAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TaxId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaxType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    TaxRate = table.Column<decimal>(type: "decimal(9,4)", precision: 18, scale: 3, nullable: true),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    VoidReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    VoidedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Income", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Income_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Income_Amounts", "[NetAmount] > 0 AND [TaxAmount] >= 0 AND [Total] = [NetAmount] + [TaxAmount]");
                    table.CheckConstraint("CK_Income_PostedHasNumber", "[Status] = 'Draft' OR ([Number] IS NOT NULL AND [DisplayNumber] IS NOT NULL)");
                    table.CheckConstraint("CK_Income_VoidNeedsReason", "[Status] <> 'Voided' OR ([VoidReason] IS NOT NULL AND [VoidedAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Income_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Income_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Income_Customer_ActivityId_CustomerId",
                        columns: x => new { x.ActivityId, x.CustomerId },
                        principalSchema: "core",
                        principalTable: "Customer",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Income_FinancialAccount_ActivityId_FinancialAccountId",
                        columns: x => new { x.ActivityId, x.FinancialAccountId },
                        principalSchema: "finance",
                        principalTable: "FinancialAccount",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Income_IncomeCategory_ActivityId_CategoryId",
                        columns: x => new { x.ActivityId, x.CategoryId },
                        principalSchema: "finance",
                        principalTable: "IncomeCategory",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Income_Tax_ActivityId_TaxId",
                        columns: x => new { x.ActivityId, x.TaxId },
                        principalSchema: "core",
                        principalTable: "Tax",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_BranchId",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_CategoryId",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_FinancialAccountId",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "FinancialAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_Number",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "Number" },
                unique: true,
                filter: "[Number] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_Status_DocumentDate",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "Status", "DocumentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_SupplierId",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expense_ActivityId_TaxId",
                schema: "finance",
                table: "Expense",
                columns: new[] { "ActivityId", "TaxId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseCategory_ActivityId_Code",
                schema: "finance",
                table: "ExpenseCategory",
                columns: new[] { "ActivityId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_BranchId",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_CategoryId",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_CustomerId",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_FinancialAccountId",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "FinancialAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_Number",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "Number" },
                unique: true,
                filter: "[Number] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_Status_DocumentDate",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "Status", "DocumentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Income_ActivityId_TaxId",
                schema: "finance",
                table: "Income",
                columns: new[] { "ActivityId", "TaxId" });

            migrationBuilder.CreateIndex(
                name: "IX_IncomeCategory_ActivityId_Code",
                schema: "finance",
                table: "IncomeCategory",
                columns: new[] { "ActivityId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Expense",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "Income",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ExpenseCategory",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "IncomeCategory",
                schema: "finance");
        }
    }
}
