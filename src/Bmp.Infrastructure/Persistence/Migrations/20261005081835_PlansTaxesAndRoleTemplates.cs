using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlansTaxesAndRoleTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LimitDefinition",
                schema: "platform",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LimitDefinition", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Plan",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsTrial = table.Column<bool>(type: "bit", nullable: false),
                    TrialDays = table.Column<int>(type: "int", nullable: true),
                    BillingCycle = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Price = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CurrencyCode = table.Column<string>(type: "char(3)", maxLength: 256, nullable: false),
                    IsPublic = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plan", x => x.Id);
                    table.CheckConstraint("CK_Plan_TrialDays", "[IsTrial] = 0 OR [TrialDays] > 0");
                    table.ForeignKey(
                        name: "FK_Plan_Currency_CurrencyCode",
                        column: x => x.CurrencyCode,
                        principalSchema: "platform",
                        principalTable: "Currency",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "SystemRoleTemplate",
                schema: "platform",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultBranchScope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    MaxDiscountPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemRoleTemplate", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "TaxTemplate",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CountryCode = table.Column<string>(type: "char(2)", maxLength: 256, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    TaxType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxTemplate", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaxTemplate_Country_CountryCode",
                        column: x => x.CountryCode,
                        principalSchema: "platform",
                        principalTable: "Country",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "PlanLimit",
                schema: "platform",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Value = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanLimit", x => new { x.PlanId, x.LimitKey });
                    table.ForeignKey(
                        name: "FK_PlanLimit_LimitDefinition_LimitKey",
                        column: x => x.LimitKey,
                        principalSchema: "platform",
                        principalTable: "LimitDefinition",
                        principalColumn: "Key");
                    table.ForeignKey(
                        name: "FK_PlanLimit_Plan_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "platform",
                        principalTable: "Plan",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PlanModule",
                schema: "platform",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ModuleCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanModule", x => new { x.PlanId, x.ModuleCode });
                    table.ForeignKey(
                        name: "FK_PlanModule_Module_ModuleCode",
                        column: x => x.ModuleCode,
                        principalSchema: "platform",
                        principalTable: "Module",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_PlanModule_Plan_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "platform",
                        principalTable: "Plan",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SystemRoleTemplatePermission",
                schema: "platform",
                columns: table => new
                {
                    TemplateKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PermissionCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemRoleTemplatePermission", x => new { x.TemplateKey, x.PermissionCode });
                    table.ForeignKey(
                        name: "FK_SystemRoleTemplatePermission_Permission_PermissionCode",
                        column: x => x.PermissionCode,
                        principalSchema: "platform",
                        principalTable: "Permission",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_SystemRoleTemplatePermission_SystemRoleTemplate_TemplateKey",
                        column: x => x.TemplateKey,
                        principalSchema: "platform",
                        principalTable: "SystemRoleTemplate",
                        principalColumn: "Key");
                });

            migrationBuilder.CreateTable(
                name: "TaxTemplateRate",
                schema: "platform",
                columns: table => new
                {
                    TaxTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxTemplateRate", x => new { x.TaxTemplateId, x.EffectiveFrom });
                    table.CheckConstraint("CK_TaxTemplateRate_Period", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
                    table.CheckConstraint("CK_TaxTemplateRate_Rate", "[Rate] BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_TaxTemplateRate_TaxTemplate_TaxTemplateId",
                        column: x => x.TaxTemplateId,
                        principalSchema: "platform",
                        principalTable: "TaxTemplate",
                        principalColumn: "Id");
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "LimitDefinition",
                columns: new[] { "Key", "NameKey", "Unit" },
                values: new object[,]
                {
                    { "MAX_BRANCHES", "Limits.MAX_BRANCHES", "Count" },
                    { "MAX_INVOICES_MONTH", "Limits.MAX_INVOICES_MONTH", "Count" },
                    { "MAX_PRODUCTS", "Limits.MAX_PRODUCTS", "Count" },
                    { "MAX_STORAGE", "Limits.MAX_STORAGE", "Megabytes" },
                    { "MAX_USERS", "Limits.MAX_USERS", "Count" },
                    { "MAX_WAREHOUSES", "Limits.MAX_WAREHOUSES", "Count" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Plan",
                columns: new[] { "Id", "BillingCycle", "Code", "CurrencyCode", "IsPublic", "IsTrial", "Name", "Price", "Status", "TrialDays" },
                values: new object[,]
                {
                    { new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), null, "TRIAL", "OMR", false, true, "Trial", 0m, "Active", 14 },
                    { new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), "Monthly", "PRO_M", "OMR", false, false, "Professional (monthly)", 0m, "Active", null },
                    { new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), "Yearly", "BASIC_Y", "OMR", false, false, "Basic (yearly)", 0m, "Active", null },
                    { new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), "Yearly", "PRO_Y", "OMR", false, false, "Professional (yearly)", 0m, "Active", null },
                    { new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), "Monthly", "BASIC_M", "OMR", false, false, "Basic (monthly)", 0m, "Active", null },
                    { new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), "Monthly", "STANDARD_M", "OMR", false, false, "Standard (monthly)", 0m, "Active", null },
                    { new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), "Yearly", "STANDARD_Y", "OMR", false, false, "Standard (yearly)", 0m, "Active", null }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "SystemRoleTemplate",
                columns: new[] { "Key", "DefaultBranchScope", "MaxDiscountPercent", "NameKey" },
                values: new object[,]
                {
                    { "Accountant", "All", 0m, "Roles.Accountant" },
                    { "Cashier", "Assigned", 5m, "Roles.Cashier" },
                    { "Manager", "All", 20m, "Roles.Manager" },
                    { "Owner", "All", null, "Roles.Owner" },
                    { "Sales", "Assigned", 10m, "Roles.Sales" },
                    { "Storekeeper", "Assigned", 0m, "Roles.Storekeeper" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "TaxTemplate",
                columns: new[] { "Id", "Code", "CountryCode", "NameKey", "Status", "TaxType" },
                values: new object[,]
                {
                    { new Guid("c68938c8-fb60-2972-ea6b-dadd4de4ad41"), "VAT_STANDARD", "OM", "TaxTemplates.OM.VAT_STANDARD", "Active", "Standard" },
                    { new Guid("d001fc0a-cf45-4ba2-b81d-8d9624914a15"), "VAT_EXEMPT", "OM", "TaxTemplates.OM.VAT_EXEMPT", "Active", "Exempt" },
                    { new Guid("f5925222-9086-7e79-118e-cbb09aeffd1b"), "VAT_ZERO", "OM", "TaxTemplates.OM.VAT_ZERO", "Active", "ZeroRated" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "PlanLimit",
                columns: new[] { "LimitKey", "PlanId", "Value" },
                values: new object[,]
                {
                    { "MAX_BRANCHES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), 1L },
                    { "MAX_INVOICES_MONTH", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), 100L },
                    { "MAX_PRODUCTS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), 100L },
                    { "MAX_STORAGE", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), 200L },
                    { "MAX_USERS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), 3L },
                    { "MAX_WAREHOUSES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f"), 2L },
                    { "MAX_BRANCHES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), -1L },
                    { "MAX_INVOICES_MONTH", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), -1L },
                    { "MAX_PRODUCTS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), -1L },
                    { "MAX_STORAGE", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), 51200L },
                    { "MAX_USERS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), -1L },
                    { "MAX_WAREHOUSES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0"), -1L },
                    { "MAX_BRANCHES", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), 1L },
                    { "MAX_INVOICES_MONTH", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), 500L },
                    { "MAX_PRODUCTS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), 1000L },
                    { "MAX_STORAGE", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), 1024L },
                    { "MAX_USERS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), 3L },
                    { "MAX_WAREHOUSES", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc"), 1L },
                    { "MAX_BRANCHES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), -1L },
                    { "MAX_INVOICES_MONTH", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), -1L },
                    { "MAX_PRODUCTS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), -1L },
                    { "MAX_STORAGE", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), 51200L },
                    { "MAX_USERS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), -1L },
                    { "MAX_WAREHOUSES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491"), -1L },
                    { "MAX_BRANCHES", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), 1L },
                    { "MAX_INVOICES_MONTH", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), 500L },
                    { "MAX_PRODUCTS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), 1000L },
                    { "MAX_STORAGE", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), 1024L },
                    { "MAX_USERS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), 3L },
                    { "MAX_WAREHOUSES", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008"), 1L },
                    { "MAX_BRANCHES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), 3L },
                    { "MAX_INVOICES_MONTH", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), 5000L },
                    { "MAX_PRODUCTS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), 10000L },
                    { "MAX_STORAGE", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), 10240L },
                    { "MAX_USERS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), 10L },
                    { "MAX_WAREHOUSES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71"), 6L },
                    { "MAX_BRANCHES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), 3L },
                    { "MAX_INVOICES_MONTH", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), 5000L },
                    { "MAX_PRODUCTS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), 10000L },
                    { "MAX_STORAGE", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), 10240L },
                    { "MAX_USERS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), 10L },
                    { "MAX_WAREHOUSES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d"), 6L }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "PlanModule",
                columns: new[] { "ModuleCode", "PlanId" },
                values: new object[,]
                {
                    { "AUDIT", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "BRANCHES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "CUSTOMERS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "EXPENSES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "INVENTORY", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "PAYMENTS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "PLATFORM", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "POS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "PRODUCTS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "PURCHASES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "REPORTS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "SALES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "SALES_ORDERS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "SETTINGS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "SUPPLIERS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "TAXES", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "USERS", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "AUDIT", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "BRANCHES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "CUSTOMERS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "EXPENSES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "INVENTORY", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "ONLINE_PAYMENTS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "PAYMENTS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "PLATFORM", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "POS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "PRODUCTS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "PURCHASES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "REPORTS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "SALES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "SALES_ORDERS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "SETTINGS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "SUPPLIERS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "TAXES", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "USERS", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "AUDIT", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "BRANCHES", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "CUSTOMERS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "PAYMENTS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "PLATFORM", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "POS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "PRODUCTS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "REPORTS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "SALES", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "SETTINGS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "TAXES", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "USERS", new Guid("8bafd35c-045d-bcbb-841f-6ca79ca528dc") },
                    { "AUDIT", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "BRANCHES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "CUSTOMERS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "EXPENSES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "INVENTORY", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "ONLINE_PAYMENTS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "PAYMENTS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "PLATFORM", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "POS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "PRODUCTS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "PURCHASES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "REPORTS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "SALES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "SALES_ORDERS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "SETTINGS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "SUPPLIERS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "TAXES", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "USERS", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "AUDIT", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "BRANCHES", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "CUSTOMERS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "PAYMENTS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "PLATFORM", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "POS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "PRODUCTS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "REPORTS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "SALES", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "SETTINGS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "TAXES", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "USERS", new Guid("931c976f-c84d-a3a5-63f3-fb331b93c008") },
                    { "AUDIT", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "BRANCHES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "CUSTOMERS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "EXPENSES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "INVENTORY", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "PAYMENTS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "PLATFORM", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "POS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "PRODUCTS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "PURCHASES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "REPORTS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "SALES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "SETTINGS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "SUPPLIERS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "TAXES", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "USERS", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "AUDIT", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "BRANCHES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "CUSTOMERS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "EXPENSES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "INVENTORY", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "PAYMENTS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "PLATFORM", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "POS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "PRODUCTS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "PURCHASES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "REPORTS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "SALES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "SETTINGS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "SUPPLIERS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "TAXES", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") },
                    { "USERS", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                columns: new[] { "PermissionCode", "TemplateKey" },
                values: new object[,]
                {
                    { "Accounts.Manage", "Accountant" },
                    { "Accounts.View", "Accountant" },
                    { "Activity.View", "Accountant" },
                    { "Branches.View", "Accountant" },
                    { "CreditNotes.Issue", "Accountant" },
                    { "CreditNotes.View", "Accountant" },
                    { "CustomerCredit.Apply", "Accountant" },
                    { "Customers.Manage", "Accountant" },
                    { "Customers.ManageCreditLimit", "Accountant" },
                    { "Customers.View", "Accountant" },
                    { "Dashboard.View", "Accountant" },
                    { "Expenses.Manage", "Accountant" },
                    { "Expenses.View", "Accountant" },
                    { "Income.Manage", "Accountant" },
                    { "Income.View", "Accountant" },
                    { "Inventory.Approve", "Accountant" },
                    { "Inventory.View", "Accountant" },
                    { "Inventory.ViewValuation", "Accountant" },
                    { "Invoices.Cancel", "Accountant" },
                    { "Invoices.View", "Accountant" },
                    { "OnlinePayments.Initiate", "Accountant" },
                    { "OnlinePayments.Refund", "Accountant" },
                    { "OnlinePayments.View", "Accountant" },
                    { "Payments.Allocate", "Accountant" },
                    { "Payments.Disburse", "Accountant" },
                    { "Payments.Receive", "Accountant" },
                    { "Payments.Refund", "Accountant" },
                    { "Payments.View", "Accountant" },
                    { "Payments.Void", "Accountant" },
                    { "Products.View", "Accountant" },
                    { "Products.ViewCost", "Accountant" },
                    { "PurchaseInvoices.Manage", "Accountant" },
                    { "PurchaseInvoices.Post", "Accountant" },
                    { "PurchaseInvoices.View", "Accountant" },
                    { "PurchaseOrders.View", "Accountant" },
                    { "PurchaseReturns.Manage", "Accountant" },
                    { "PurchaseReturns.Post", "Accountant" },
                    { "Reports.Export", "Accountant" },
                    { "Reports.Finance", "Accountant" },
                    { "Reports.Inventory", "Accountant" },
                    { "Reports.Purchases", "Accountant" },
                    { "Reports.Sales", "Accountant" },
                    { "Reports.Tax", "Accountant" },
                    { "Returns.Post", "Accountant" },
                    { "SalesOrders.View", "Accountant" },
                    { "Settings.View", "Accountant" },
                    { "Suppliers.Manage", "Accountant" },
                    { "Suppliers.View", "Accountant" },
                    { "Taxes.Manage", "Accountant" },
                    { "Taxes.View", "Accountant" },
                    { "Warehouses.View", "Accountant" },
                    { "Activity.View", "Cashier" },
                    { "Branches.View", "Cashier" },
                    { "Customers.View", "Cashier" },
                    { "Inventory.View", "Cashier" },
                    { "Invoices.Create", "Cashier" },
                    { "Invoices.Issue", "Cashier" },
                    { "Invoices.View", "Cashier" },
                    { "OnlinePayments.Initiate", "Cashier" },
                    { "Payments.Receive", "Cashier" },
                    { "Payments.View", "Cashier" },
                    { "Pos.Use", "Cashier" },
                    { "Products.View", "Cashier" },
                    { "Taxes.View", "Cashier" },
                    { "Warehouses.View", "Cashier" },
                    { "Accounts.View", "Manager" },
                    { "Activity.Edit", "Manager" },
                    { "Activity.View", "Manager" },
                    { "Branches.Manage", "Manager" },
                    { "Branches.View", "Manager" },
                    { "CreditNotes.Issue", "Manager" },
                    { "CreditNotes.View", "Manager" },
                    { "CustomerCredit.Apply", "Manager" },
                    { "Customers.Manage", "Manager" },
                    { "Customers.ManageCreditLimit", "Manager" },
                    { "Customers.View", "Manager" },
                    { "Dashboard.View", "Manager" },
                    { "Expenses.Manage", "Manager" },
                    { "Expenses.View", "Manager" },
                    { "Income.Manage", "Manager" },
                    { "Income.View", "Manager" },
                    { "Inventory.Adjust", "Manager" },
                    { "Inventory.Approve", "Manager" },
                    { "Inventory.Count", "Manager" },
                    { "Inventory.OpeningBalance", "Manager" },
                    { "Inventory.Transfer", "Manager" },
                    { "Inventory.View", "Manager" },
                    { "Inventory.ViewValuation", "Manager" },
                    { "Invoices.Cancel", "Manager" },
                    { "Invoices.Create", "Manager" },
                    { "Invoices.Discount", "Manager" },
                    { "Invoices.EditPrice", "Manager" },
                    { "Invoices.Issue", "Manager" },
                    { "Invoices.OverrideCreditLimit", "Manager" },
                    { "Invoices.View", "Manager" },
                    { "OnlinePayments.Initiate", "Manager" },
                    { "OnlinePayments.View", "Manager" },
                    { "Payments.Allocate", "Manager" },
                    { "Payments.Disburse", "Manager" },
                    { "Payments.Receive", "Manager" },
                    { "Payments.Refund", "Manager" },
                    { "Payments.View", "Manager" },
                    { "Pos.Use", "Manager" },
                    { "Products.Manage", "Manager" },
                    { "Products.ManagePrices", "Manager" },
                    { "Products.View", "Manager" },
                    { "Products.ViewCost", "Manager" },
                    { "PurchaseInvoices.Manage", "Manager" },
                    { "PurchaseInvoices.Post", "Manager" },
                    { "PurchaseInvoices.View", "Manager" },
                    { "PurchaseOrders.Approve", "Manager" },
                    { "PurchaseOrders.Manage", "Manager" },
                    { "PurchaseOrders.View", "Manager" },
                    { "PurchaseReturns.Manage", "Manager" },
                    { "PurchaseReturns.Post", "Manager" },
                    { "Reports.Export", "Manager" },
                    { "Reports.Finance", "Manager" },
                    { "Reports.Inventory", "Manager" },
                    { "Reports.Purchases", "Manager" },
                    { "Reports.Sales", "Manager" },
                    { "Returns.Create", "Manager" },
                    { "Returns.Post", "Manager" },
                    { "Roles.View", "Manager" },
                    { "SalesOrders.Confirm", "Manager" },
                    { "SalesOrders.Manage", "Manager" },
                    { "SalesOrders.View", "Manager" },
                    { "Settings.View", "Manager" },
                    { "Suppliers.Manage", "Manager" },
                    { "Suppliers.View", "Manager" },
                    { "Taxes.View", "Manager" },
                    { "Users.Manage", "Manager" },
                    { "Users.View", "Manager" },
                    { "Warehouses.Manage", "Manager" },
                    { "Warehouses.View", "Manager" },
                    { "Accounts.Manage", "Owner" },
                    { "Accounts.View", "Owner" },
                    { "Activity.Edit", "Owner" },
                    { "Activity.View", "Owner" },
                    { "Audit.View", "Owner" },
                    { "Branches.Manage", "Owner" },
                    { "Branches.View", "Owner" },
                    { "CreditNotes.Issue", "Owner" },
                    { "CreditNotes.View", "Owner" },
                    { "CustomerCredit.Apply", "Owner" },
                    { "Customers.Manage", "Owner" },
                    { "Customers.ManageCreditLimit", "Owner" },
                    { "Customers.View", "Owner" },
                    { "Dashboard.View", "Owner" },
                    { "Data.Export", "Owner" },
                    { "Expenses.Manage", "Owner" },
                    { "Expenses.View", "Owner" },
                    { "Income.Manage", "Owner" },
                    { "Income.View", "Owner" },
                    { "Inventory.Adjust", "Owner" },
                    { "Inventory.AllowNegative", "Owner" },
                    { "Inventory.Approve", "Owner" },
                    { "Inventory.Count", "Owner" },
                    { "Inventory.OpeningBalance", "Owner" },
                    { "Inventory.Transfer", "Owner" },
                    { "Inventory.View", "Owner" },
                    { "Inventory.ViewValuation", "Owner" },
                    { "Invoices.Cancel", "Owner" },
                    { "Invoices.Create", "Owner" },
                    { "Invoices.Discount", "Owner" },
                    { "Invoices.EditPrice", "Owner" },
                    { "Invoices.Issue", "Owner" },
                    { "Invoices.OverrideCreditLimit", "Owner" },
                    { "Invoices.View", "Owner" },
                    { "OnlinePayments.Initiate", "Owner" },
                    { "OnlinePayments.ManageGateway", "Owner" },
                    { "OnlinePayments.Refund", "Owner" },
                    { "OnlinePayments.View", "Owner" },
                    { "Payments.Allocate", "Owner" },
                    { "Payments.Disburse", "Owner" },
                    { "Payments.Receive", "Owner" },
                    { "Payments.Refund", "Owner" },
                    { "Payments.View", "Owner" },
                    { "Payments.Void", "Owner" },
                    { "Pos.Use", "Owner" },
                    { "Products.Manage", "Owner" },
                    { "Products.ManagePrices", "Owner" },
                    { "Products.View", "Owner" },
                    { "Products.ViewCost", "Owner" },
                    { "PurchaseInvoices.Manage", "Owner" },
                    { "PurchaseInvoices.Post", "Owner" },
                    { "PurchaseInvoices.View", "Owner" },
                    { "PurchaseOrders.Approve", "Owner" },
                    { "PurchaseOrders.Manage", "Owner" },
                    { "PurchaseOrders.View", "Owner" },
                    { "PurchaseReturns.Manage", "Owner" },
                    { "PurchaseReturns.Post", "Owner" },
                    { "Reports.Export", "Owner" },
                    { "Reports.Finance", "Owner" },
                    { "Reports.Inventory", "Owner" },
                    { "Reports.Purchases", "Owner" },
                    { "Reports.Sales", "Owner" },
                    { "Reports.Tax", "Owner" },
                    { "Returns.Create", "Owner" },
                    { "Returns.Post", "Owner" },
                    { "Roles.Manage", "Owner" },
                    { "Roles.View", "Owner" },
                    { "SalesOrders.Confirm", "Owner" },
                    { "SalesOrders.Manage", "Owner" },
                    { "SalesOrders.View", "Owner" },
                    { "Settings.Manage", "Owner" },
                    { "Settings.View", "Owner" },
                    { "Subscription.View", "Owner" },
                    { "Suppliers.Manage", "Owner" },
                    { "Suppliers.View", "Owner" },
                    { "Taxes.Manage", "Owner" },
                    { "Taxes.View", "Owner" },
                    { "Users.Manage", "Owner" },
                    { "Users.View", "Owner" },
                    { "Warehouses.Manage", "Owner" },
                    { "Warehouses.View", "Owner" },
                    { "Activity.View", "Sales" },
                    { "Branches.View", "Sales" },
                    { "CreditNotes.View", "Sales" },
                    { "CustomerCredit.Apply", "Sales" },
                    { "Customers.Manage", "Sales" },
                    { "Customers.View", "Sales" },
                    { "Dashboard.View", "Sales" },
                    { "Inventory.View", "Sales" },
                    { "Invoices.Create", "Sales" },
                    { "Invoices.EditPrice", "Sales" },
                    { "Invoices.Issue", "Sales" },
                    { "Invoices.View", "Sales" },
                    { "OnlinePayments.Initiate", "Sales" },
                    { "OnlinePayments.View", "Sales" },
                    { "Payments.Receive", "Sales" },
                    { "Payments.View", "Sales" },
                    { "Pos.Use", "Sales" },
                    { "Products.View", "Sales" },
                    { "Reports.Sales", "Sales" },
                    { "Returns.Create", "Sales" },
                    { "Returns.Post", "Sales" },
                    { "SalesOrders.Confirm", "Sales" },
                    { "SalesOrders.Manage", "Sales" },
                    { "SalesOrders.View", "Sales" },
                    { "Taxes.View", "Sales" },
                    { "Warehouses.View", "Sales" },
                    { "Activity.View", "Storekeeper" },
                    { "Branches.View", "Storekeeper" },
                    { "Dashboard.View", "Storekeeper" },
                    { "Inventory.Adjust", "Storekeeper" },
                    { "Inventory.Count", "Storekeeper" },
                    { "Inventory.Transfer", "Storekeeper" },
                    { "Inventory.View", "Storekeeper" },
                    { "Products.Manage", "Storekeeper" },
                    { "Products.View", "Storekeeper" },
                    { "PurchaseOrders.View", "Storekeeper" },
                    { "Reports.Inventory", "Storekeeper" },
                    { "SalesOrders.View", "Storekeeper" },
                    { "Suppliers.View", "Storekeeper" },
                    { "Warehouses.Manage", "Storekeeper" },
                    { "Warehouses.View", "Storekeeper" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "TaxTemplateRate",
                columns: new[] { "EffectiveFrom", "TaxTemplateId", "EffectiveTo", "Rate" },
                values: new object[,]
                {
                    { new DateOnly(2021, 4, 16), new Guid("c68938c8-fb60-2972-ea6b-dadd4de4ad41"), null, 5m },
                    { new DateOnly(2021, 4, 16), new Guid("d001fc0a-cf45-4ba2-b81d-8d9624914a15"), null, 0m },
                    { new DateOnly(2021, 4, 16), new Guid("f5925222-9086-7e79-118e-cbb09aeffd1b"), null, 0m }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plan_Code",
                schema: "platform",
                table: "Plan",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plan_CurrencyCode",
                schema: "platform",
                table: "Plan",
                column: "CurrencyCode");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLimit_LimitKey",
                schema: "platform",
                table: "PlanLimit",
                column: "LimitKey");

            migrationBuilder.CreateIndex(
                name: "IX_PlanModule_ModuleCode",
                schema: "platform",
                table: "PlanModule",
                column: "ModuleCode");

            migrationBuilder.CreateIndex(
                name: "IX_SystemRoleTemplatePermission_PermissionCode",
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                column: "PermissionCode");

            migrationBuilder.CreateIndex(
                name: "IX_TaxTemplate_CountryCode_Code",
                schema: "platform",
                table: "TaxTemplate",
                columns: new[] { "CountryCode", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanLimit",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "PlanModule",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "SystemRoleTemplatePermission",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "TaxTemplateRate",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "LimitDefinition",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Plan",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "SystemRoleTemplate",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "TaxTemplate",
                schema: "platform");
        }
    }
}
