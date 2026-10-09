using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnlinePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ops");

            migrationBuilder.AddColumn<Guid>(
                name: "OnlinePaymentTransactionId",
                schema: "finance",
                table: "Payment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                schema: "ops",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Xml = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PaymentGateway",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    SupportsRefund = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentGateway", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ActivityPaymentGateway",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentGatewayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Mode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    PublishableKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SecretKeyProtected = table.Column<string>(type: "nvarchar(max)", maxLength: 256, nullable: false),
                    WebhookSecretProtected = table.Column<string>(type: "nvarchar(max)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    FinancialAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityPaymentGateway", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ActivityPaymentGateway_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_ActivityPaymentGateway_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ActivityPaymentGateway_FinancialAccount_ActivityId_FinancialAccountId",
                        columns: x => new { x.ActivityId, x.FinancialAccountId },
                        principalSchema: "finance",
                        principalTable: "FinancialAccount",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_ActivityPaymentGateway_PaymentGateway_PaymentGatewayId",
                        column: x => x.PaymentGatewayId,
                        principalSchema: "platform",
                        principalTable: "PaymentGateway",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PaymentWebhookEvent",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentGatewayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProviderEventId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OnlinePaymentTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    SignatureValid = table.Column<bool>(type: "bit", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", maxLength: 256, nullable: false),
                    ProcessingStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ProcessingError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ProcessedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentWebhookEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentWebhookEvent_PaymentGateway_PaymentGatewayId",
                        column: x => x.PaymentGatewayId,
                        principalSchema: "platform",
                        principalTable: "PaymentGateway",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OnlinePaymentTransaction",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActivityPaymentGatewayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentGatewayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CurrencyCode = table.Column<string>(type: "char(3)", maxLength: 256, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProviderSessionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProviderTransactionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    LastQueriedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnlinePaymentTransaction", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_OnlinePaymentTransaction_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_OnlinePaymentTransaction_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_OnlinePaymentTransaction_ActivityPaymentGateway_ActivityId_ActivityPaymentGatewayId",
                        columns: x => new { x.ActivityId, x.ActivityPaymentGatewayId },
                        principalSchema: "finance",
                        principalTable: "ActivityPaymentGateway",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_OnlinePaymentTransaction_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OnlinePaymentTransaction_Invoice_ActivityId_InvoiceId",
                        columns: x => new { x.ActivityId, x.InvoiceId },
                        principalSchema: "sales",
                        principalTable: "Invoice",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_OnlinePaymentTransaction_PaymentGateway_PaymentGatewayId",
                        column: x => x.PaymentGatewayId,
                        principalSchema: "platform",
                        principalTable: "PaymentGateway",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OnlinePaymentTransaction_Payment_ActivityId_PaymentId",
                        columns: x => new { x.ActivityId, x.PaymentId },
                        principalSchema: "finance",
                        principalTable: "Payment",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "OnlineRefund",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OnlinePaymentTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ProviderRefundId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RefundPaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnlineRefund", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_OnlineRefund_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_OnlineRefund_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_OnlineRefund_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OnlineRefund_OnlinePaymentTransaction_ActivityId_OnlinePaymentTransactionId",
                        columns: x => new { x.ActivityId, x.OnlinePaymentTransactionId },
                        principalSchema: "finance",
                        principalTable: "OnlinePaymentTransaction",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_OnlineRefund_Payment_ActivityId_RefundPaymentId",
                        columns: x => new { x.ActivityId, x.RefundPaymentId },
                        principalSchema: "finance",
                        principalTable: "Payment",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "PaymentGateway",
                columns: new[] { "Id", "Code", "Name", "Status", "SupportsRefund" },
                values: new object[] { new Guid("5d2c1f0a-7b9e-4a3d-9c61-0e8f3a4b7d01"), "THAWANI", "Thawani", "Active", true });

            migrationBuilder.CreateIndex(
                name: "IX_Payment_OnlinePaymentTransactionId",
                schema: "finance",
                table: "Payment",
                column: "OnlinePaymentTransactionId",
                unique: true,
                filter: "[OnlinePaymentTransactionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityPaymentGateway_ActivityId_FinancialAccountId",
                schema: "finance",
                table: "ActivityPaymentGateway",
                columns: new[] { "ActivityId", "FinancialAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityPaymentGateway_ActivityId_PaymentGatewayId",
                schema: "finance",
                table: "ActivityPaymentGateway",
                columns: new[] { "ActivityId", "PaymentGatewayId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityPaymentGateway_PaymentGatewayId",
                schema: "finance",
                table: "ActivityPaymentGateway",
                column: "PaymentGatewayId");

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePaymentTransaction_ActivityId_ActivityPaymentGatewayId",
                schema: "finance",
                table: "OnlinePaymentTransaction",
                columns: new[] { "ActivityId", "ActivityPaymentGatewayId" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePaymentTransaction_ActivityId_InvoiceId",
                schema: "finance",
                table: "OnlinePaymentTransaction",
                columns: new[] { "ActivityId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePaymentTransaction_ActivityId_PaymentId",
                schema: "finance",
                table: "OnlinePaymentTransaction",
                columns: new[] { "ActivityId", "PaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePaymentTransaction_ActivityId_Status_ExpiresAtUtc",
                schema: "finance",
                table: "OnlinePaymentTransaction",
                columns: new[] { "ActivityId", "Status", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePaymentTransaction_PaymentGatewayId_ProviderTransactionId",
                schema: "finance",
                table: "OnlinePaymentTransaction",
                columns: new[] { "PaymentGatewayId", "ProviderTransactionId" },
                unique: true,
                filter: "[ProviderTransactionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePaymentTransaction_Reference",
                schema: "finance",
                table: "OnlinePaymentTransaction",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OnlineRefund_ActivityId_OnlinePaymentTransactionId",
                schema: "finance",
                table: "OnlineRefund",
                columns: new[] { "ActivityId", "OnlinePaymentTransactionId" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlineRefund_ActivityId_RefundPaymentId",
                schema: "finance",
                table: "OnlineRefund",
                columns: new[] { "ActivityId", "RefundPaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlineRefund_ProviderRefundId",
                schema: "finance",
                table: "OnlineRefund",
                column: "ProviderRefundId",
                unique: true,
                filter: "[ProviderRefundId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentGateway_Code",
                schema: "platform",
                table: "PaymentGateway",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentWebhookEvent_ActivityId_ProcessingStatus",
                schema: "finance",
                table: "PaymentWebhookEvent",
                columns: new[] { "ActivityId", "ProcessingStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentWebhookEvent_PaymentGatewayId_ProviderEventId",
                schema: "finance",
                table: "PaymentWebhookEvent",
                columns: new[] { "PaymentGatewayId", "ProviderEventId" },
                unique: true);

            // E-12: a received webhook is evidence. It is never deleted, and only the processor's verdict columns may change.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [finance].[TR_PaymentWebhookEvent_Protected] ON [finance].[PaymentWebhookEvent]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted)
                        THROW 51006, 'Payment webhook events are never deleted.', 1;
                    IF UPDATE([PaymentGatewayId]) OR UPDATE([ProviderEventId]) OR UPDATE([ReceivedAtUtc]) OR UPDATE([PayloadJson])
                        THROW 51007, 'A payment webhook event keeps what was received; only its processing result may change.', 1;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [finance].[TR_PaymentWebhookEvent_Protected]");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys",
                schema: "ops");

            migrationBuilder.DropTable(
                name: "OnlineRefund",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PaymentWebhookEvent",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "OnlinePaymentTransaction",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ActivityPaymentGateway",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PaymentGateway",
                schema: "platform");

            migrationBuilder.DropIndex(
                name: "IX_Payment_OnlinePaymentTransactionId",
                schema: "finance",
                table: "Payment");

            migrationBuilder.DropColumn(
                name: "OnlinePaymentTransactionId",
                schema: "finance",
                table: "Payment");
        }
    }
}
