using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HumanResources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "hr");

            migrationBuilder.CreateTable(
                name: "Department",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("PK_Department", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Department_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_Department_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "HrSettings",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeekendMask = table.Column<int>(type: "int", nullable: false),
                    ShiftStart = table.Column<TimeOnly>(type: "time", nullable: false),
                    ShiftHours = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    LateGraceMinutes = table.Column<int>(type: "int", nullable: false),
                    OvertimeRate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    DaysPerMonth = table.Column<int>(type: "int", nullable: false),
                    EmployeeSocialRate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    EmployerSocialRate = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    SocialInsuranceCap = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HrSettings", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_HrSettings_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_HrSettings_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "JobPosition",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("PK_JobPosition", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_JobPosition_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_JobPosition_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LeaveType",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    DaysPerYear = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    IsPaid = table.Column<bool>(type: "bit", nullable: false),
                    CountsCalendarDays = table.Column<bool>(type: "bit", nullable: false),
                    CarryOverMax = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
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
                    table.PrimaryKey("PK_LeaveType", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_LeaveType_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_LeaveType_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PayrollRun",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    TotalGross = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TotalDeductions = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TotalNet = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TotalEmployerSocial = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    FinancialAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpenseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PaidAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollRun", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PayrollRun_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PayrollRun_Period", "[Month] BETWEEN 1 AND 12 AND [Year] BETWEEN 2000 AND 2100");
                    table.ForeignKey(
                        name: "FK_PayrollRun_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollRun_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PayrollRun_Expense_ActivityId_ExpenseId",
                        columns: x => new { x.ActivityId, x.ExpenseId },
                        principalSchema: "finance",
                        principalTable: "Expense",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PayrollRun_FinancialAccount_ActivityId_FinancialAccountId",
                        columns: x => new { x.ActivityId, x.FinancialAccountId },
                        principalSchema: "finance",
                        principalTable: "FinancialAccount",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PublicHoliday",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicHoliday", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PublicHoliday_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_PublicHoliday_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Employee",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    FullNameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Gender = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    Nationality = table.Column<string>(type: "char(2)", maxLength: 256, nullable: true),
                    CivilId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    PassportNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Address = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    EmergencyContactName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    EmergencyContactPhone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PositionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ManagerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HireDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ProbationEndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    EmploymentType = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    TerminationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    TerminationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EndOfServiceAmount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    BankName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BankAccountNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Iban = table.Column<string>(type: "nvarchar(34)", maxLength: 34, nullable: true),
                    SocialInsuranceNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    SocialInsuranceApplies = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BasicSalary = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    HousingAllowance = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    TransportAllowance = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    OtherAllowance = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Employee", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Employee_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Employee_Salary", "[BasicSalary] >= 0 AND [HousingAllowance] >= 0 AND [TransportAllowance] >= 0 AND [OtherAllowance] >= 0");
                    table.CheckConstraint("CK_Employee_Termination", "([Status] = 'Terminated' AND [TerminationDate] IS NOT NULL) OR ([Status] = 'Active' AND [TerminationDate] IS NULL)");
                    table.ForeignKey(
                        name: "FK_Employee_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Employee_Branch_ActivityId_BranchId",
                        columns: x => new { x.ActivityId, x.BranchId },
                        principalSchema: "core",
                        principalTable: "Branch",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Employee_Department_ActivityId_DepartmentId",
                        columns: x => new { x.ActivityId, x.DepartmentId },
                        principalSchema: "hr",
                        principalTable: "Department",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Employee_Employee_ActivityId_ManagerId",
                        columns: x => new { x.ActivityId, x.ManagerId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_Employee_JobPosition_ActivityId_PositionId",
                        columns: x => new { x.ActivityId, x.PositionId },
                        principalSchema: "hr",
                        principalTable: "JobPosition",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "AttendanceRecord",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CheckIn = table.Column<TimeOnly>(type: "time", nullable: true),
                    CheckOut = table.Column<TimeOnly>(type: "time", nullable: true),
                    LateMinutes = table.Column<int>(type: "int", nullable: false),
                    OvertimeMinutes = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceRecord", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_AttendanceRecord_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_AttendanceRecord_Minutes", "[LateMinutes] >= 0 AND [OvertimeMinutes] >= 0");
                    table.ForeignKey(
                        name: "FK_AttendanceRecord_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AttendanceRecord_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "EmployeeDocument",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Number = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_EmployeeDocument", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_EmployeeDocument_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_EmployeeDocument_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EmployeeDocument_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "EmployeeLoan",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Principal = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Installment = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Balance = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    StartYear = table.Column<int>(type: "int", nullable: false),
                    StartMonth = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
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
                    table.PrimaryKey("PK_EmployeeLoan", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_EmployeeLoan_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_EmployeeLoan_Amounts", "[Principal] > 0 AND [Installment] > 0 AND [Balance] >= 0 AND [Balance] <= [Principal]");
                    table.ForeignKey(
                        name: "FK_EmployeeLoan_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EmployeeLoan_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "LeaveBalance",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaveTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Entitled = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    CarriedOver = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    Used = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveBalance", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_LeaveBalance_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_LeaveBalance_Used", "[Used] >= 0 AND [Entitled] >= 0 AND [CarriedOver] >= 0");
                    table.ForeignKey(
                        name: "FK_LeaveBalance_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LeaveBalance_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_LeaveBalance_LeaveType_ActivityId_LeaveTypeId",
                        columns: x => new { x.ActivityId, x.LeaveTypeId },
                        principalSchema: "hr",
                        principalTable: "LeaveType",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "LeaveRequest",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaveTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Days = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    DecidedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    BalanceTaken = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveRequest", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_LeaveRequest_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_LeaveRequest_Dates", "[EndDate] >= [StartDate]");
                    table.CheckConstraint("CK_LeaveRequest_Days", "[Days] > 0");
                    table.ForeignKey(
                        name: "FK_LeaveRequest_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LeaveRequest_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_LeaveRequest_LeaveType_ActivityId_LeaveTypeId",
                        columns: x => new { x.ActivityId, x.LeaveTypeId },
                        principalSchema: "hr",
                        principalTable: "LeaveType",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PayrollAdjustment",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    AppliedRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollAdjustment", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PayrollAdjustment_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PayrollAdjustment_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_PayrollAdjustment_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollAdjustment_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PayrollLine",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    EmployeeName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    EntitledDays = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    AbsentDays = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    UnpaidLeaveDays = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    OvertimeMinutes = table.Column<int>(type: "int", nullable: false),
                    Basic = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Housing = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Transport = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Other = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Overtime = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Additions = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Gross = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Absence = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SocialEmployee = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SocialEmployer = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Loan = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    OtherDeductions = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Deductions = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Net = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollLine", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_PayrollLine_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_PayrollLine_Net", "[Net] >= 0");
                    table.ForeignKey(
                        name: "FK_PayrollLine_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollLine_Employee_ActivityId_EmployeeId",
                        columns: x => new { x.ActivityId, x.EmployeeId },
                        principalSchema: "hr",
                        principalTable: "Employee",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_PayrollLine_PayrollRun_ActivityId_RunId",
                        columns: x => new { x.ActivityId, x.RunId },
                        principalSchema: "hr",
                        principalTable: "PayrollRun",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Module",
                columns: new[] { "Code", "IsCore", "NameKey", "SortOrder" },
                values: new object[] { "HR", false, "Modules.HR", 650 });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "ModuleDependency",
                columns: new[] { "DependsOnModuleCode", "ModuleCode" },
                values: new object[] { "EXPENSES", "HR" });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Permission",
                columns: new[] { "Code", "IsSensitive", "ModuleCode", "NameKey" },
                values: new object[,]
                {
                    { "Attendance.Manage", false, "HR", "Permissions.Attendance.Manage" },
                    { "Attendance.View", false, "HR", "Permissions.Attendance.View" },
                    { "Employees.Manage", false, "HR", "Permissions.Employees.Manage" },
                    { "Employees.View", false, "HR", "Permissions.Employees.View" },
                    { "Leaves.Approve", false, "HR", "Permissions.Leaves.Approve" },
                    { "Leaves.Manage", false, "HR", "Permissions.Leaves.Manage" },
                    { "Leaves.View", false, "HR", "Permissions.Leaves.View" },
                    { "Payroll.Approve", true, "HR", "Permissions.Payroll.Approve" },
                    { "Payroll.Manage", true, "HR", "Permissions.Payroll.Manage" },
                    { "Payroll.View", true, "HR", "Permissions.Payroll.View" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "PlanModule",
                columns: new[] { "ModuleCode", "PlanId" },
                values: new object[,]
                {
                    { "HR", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") },
                    { "HR", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") },
                    { "HR", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") },
                    { "HR", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") },
                    { "HR", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                columns: new[] { "PermissionCode", "TemplateKey" },
                values: new object[,]
                {
                    { "Employees.View", "Accountant" },
                    { "Payroll.Approve", "Accountant" },
                    { "Payroll.Manage", "Accountant" },
                    { "Payroll.View", "Accountant" },
                    { "Attendance.Manage", "Manager" },
                    { "Attendance.View", "Manager" },
                    { "Employees.Manage", "Manager" },
                    { "Employees.View", "Manager" },
                    { "Leaves.Approve", "Manager" },
                    { "Leaves.Manage", "Manager" },
                    { "Leaves.View", "Manager" },
                    { "Attendance.Manage", "Owner" },
                    { "Attendance.View", "Owner" },
                    { "Employees.Manage", "Owner" },
                    { "Employees.View", "Owner" },
                    { "Leaves.Approve", "Owner" },
                    { "Leaves.Manage", "Owner" },
                    { "Leaves.View", "Owner" },
                    { "Payroll.Approve", "Owner" },
                    { "Payroll.Manage", "Owner" },
                    { "Payroll.View", "Owner" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRecord_ActivityId_Date",
                schema: "hr",
                table: "AttendanceRecord",
                columns: new[] { "ActivityId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRecord_ActivityId_EmployeeId_Date",
                schema: "hr",
                table: "AttendanceRecord",
                columns: new[] { "ActivityId", "EmployeeId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Department_ActivityId_Code",
                schema: "hr",
                table: "Department",
                columns: new[] { "ActivityId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_BranchId",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_DepartmentId",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "DepartmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_EmployeeNumber",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "EmployeeNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_ManagerId",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "ManagerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_PositionId",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "PositionId" });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_Status",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ActivityId_UserId",
                schema: "hr",
                table: "Employee",
                columns: new[] { "ActivityId", "UserId" },
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeDocument_ActivityId_EmployeeId",
                schema: "hr",
                table: "EmployeeDocument",
                columns: new[] { "ActivityId", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeDocument_ActivityId_ExpiryDate",
                schema: "hr",
                table: "EmployeeDocument",
                columns: new[] { "ActivityId", "ExpiryDate" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeLoan_ActivityId_EmployeeId_Status",
                schema: "hr",
                table: "EmployeeLoan",
                columns: new[] { "ActivityId", "EmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_HrSettings_ActivityId",
                schema: "hr",
                table: "HrSettings",
                column: "ActivityId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobPosition_ActivityId_Code",
                schema: "hr",
                table: "JobPosition",
                columns: new[] { "ActivityId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaveBalance_ActivityId_EmployeeId_LeaveTypeId_Year",
                schema: "hr",
                table: "LeaveBalance",
                columns: new[] { "ActivityId", "EmployeeId", "LeaveTypeId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaveBalance_ActivityId_LeaveTypeId",
                schema: "hr",
                table: "LeaveBalance",
                columns: new[] { "ActivityId", "LeaveTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_ActivityId_EmployeeId_StartDate",
                schema: "hr",
                table: "LeaveRequest",
                columns: new[] { "ActivityId", "EmployeeId", "StartDate" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_ActivityId_LeaveTypeId",
                schema: "hr",
                table: "LeaveRequest",
                columns: new[] { "ActivityId", "LeaveTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_ActivityId_Status",
                schema: "hr",
                table: "LeaveRequest",
                columns: new[] { "ActivityId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveType_ActivityId_Code",
                schema: "hr",
                table: "LeaveType",
                columns: new[] { "ActivityId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollAdjustment_ActivityId_EmployeeId",
                schema: "hr",
                table: "PayrollAdjustment",
                columns: new[] { "ActivityId", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollAdjustment_ActivityId_Year_Month",
                schema: "hr",
                table: "PayrollAdjustment",
                columns: new[] { "ActivityId", "Year", "Month" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollLine_ActivityId_EmployeeId",
                schema: "hr",
                table: "PayrollLine",
                columns: new[] { "ActivityId", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollLine_ActivityId_RunId_EmployeeId",
                schema: "hr",
                table: "PayrollLine",
                columns: new[] { "ActivityId", "RunId", "EmployeeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRun_ActivityId_BranchId",
                schema: "hr",
                table: "PayrollRun",
                columns: new[] { "ActivityId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRun_ActivityId_ExpenseId",
                schema: "hr",
                table: "PayrollRun",
                columns: new[] { "ActivityId", "ExpenseId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRun_ActivityId_FinancialAccountId",
                schema: "hr",
                table: "PayrollRun",
                columns: new[] { "ActivityId", "FinancialAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRun_ActivityId_Year_Month",
                schema: "hr",
                table: "PayrollRun",
                columns: new[] { "ActivityId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PublicHoliday_ActivityId_Date",
                schema: "hr",
                table: "PublicHoliday",
                columns: new[] { "ActivityId", "Date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AttendanceRecord",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "EmployeeDocument",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "EmployeeLoan",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "HrSettings",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "LeaveBalance",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "LeaveRequest",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "PayrollAdjustment",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "PayrollLine",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "PublicHoliday",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "LeaveType",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "Employee",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "PayrollRun",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "Department",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "JobPosition",
                schema: "hr");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "ModuleDependency",
                keyColumns: new[] { "DependsOnModuleCode", "ModuleCode" },
                keyValues: new object[] { "EXPENSES", "HR" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "PlanModule",
                keyColumns: new[] { "ModuleCode", "PlanId" },
                keyValues: new object[] { "HR", new Guid("201cb0dd-23eb-7e62-01e6-713f1135074f") });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "PlanModule",
                keyColumns: new[] { "ModuleCode", "PlanId" },
                keyValues: new object[] { "HR", new Guid("3cfafa13-3b13-ecac-9e24-cdb8635209e0") });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "PlanModule",
                keyColumns: new[] { "ModuleCode", "PlanId" },
                keyValues: new object[] { "HR", new Guid("8d9220e6-bcf3-c98a-98b7-6a26b4b93491") });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "PlanModule",
                keyColumns: new[] { "ModuleCode", "PlanId" },
                keyValues: new object[] { "HR", new Guid("9aa84d8a-eecd-add2-c513-4135216e7a71") });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "PlanModule",
                keyColumns: new[] { "ModuleCode", "PlanId" },
                keyValues: new object[] { "HR", new Guid("ccc1771f-ee40-503d-5a6c-505241570b5d") });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Employees.View", "Accountant" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Payroll.Approve", "Accountant" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Payroll.Manage", "Accountant" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Payroll.View", "Accountant" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Attendance.Manage", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Attendance.View", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Employees.Manage", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Employees.View", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Leaves.Approve", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Leaves.Manage", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Leaves.View", "Manager" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Attendance.Manage", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Attendance.View", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Employees.Manage", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Employees.View", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Leaves.Approve", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Leaves.Manage", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Leaves.View", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Payroll.Approve", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Payroll.Manage", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "SystemRoleTemplatePermission",
                keyColumns: new[] { "PermissionCode", "TemplateKey" },
                keyValues: new object[] { "Payroll.View", "Owner" });

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Attendance.Manage");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Attendance.View");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Employees.Manage");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Employees.View");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Leaves.Approve");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Leaves.Manage");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Leaves.View");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Payroll.Approve");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Payroll.Manage");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Permission",
                keyColumn: "Code",
                keyValue: "Payroll.View");

            migrationBuilder.DeleteData(
                schema: "platform",
                table: "Module",
                keyColumn: "Code",
                keyValue: "HR");
        }
    }
}
