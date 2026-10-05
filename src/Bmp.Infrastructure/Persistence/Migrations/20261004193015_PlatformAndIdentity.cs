using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Bmp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformAndIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "platform");

            migrationBuilder.EnsureSchema(
                name: "identity");

            migrationBuilder.CreateTable(
                name: "Currency",
                schema: "platform",
                columns: table => new
                {
                    Code = table.Column<string>(type: "char(3)", maxLength: 256, nullable: false),
                    DecimalPlaces = table.Column<byte>(type: "tinyint", nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Currency", x => x.Code);
                    table.CheckConstraint("CK_Currency_DecimalPlaces", "[DecimalPlaces] BETWEEN 0 AND 3");
                });

            migrationBuilder.CreateTable(
                name: "Module",
                schema: "platform",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsCore = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Module", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Role",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Role", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "User",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PreferredCulture = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    LastActiveActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    SecurityStamp = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PhoneNumber = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "bit", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_User", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Country",
                schema: "platform",
                columns: table => new
                {
                    Code = table.Column<string>(type: "char(2)", maxLength: 256, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultCurrencyCode = table.Column<string>(type: "char(3)", maxLength: 256, nullable: false),
                    DefaultTimeZone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Country", x => x.Code);
                    table.ForeignKey(
                        name: "FK_Country_Currency_DefaultCurrencyCode",
                        column: x => x.DefaultCurrencyCode,
                        principalSchema: "platform",
                        principalTable: "Currency",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "ModuleDependency",
                schema: "platform",
                columns: table => new
                {
                    ModuleCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DependsOnModuleCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModuleDependency", x => new { x.ModuleCode, x.DependsOnModuleCode });
                    table.CheckConstraint("CK_ModuleDependency_NotSelf", "[ModuleCode] <> [DependsOnModuleCode]");
                    table.ForeignKey(
                        name: "FK_ModuleDependency_Module_DependsOnModuleCode",
                        column: x => x.DependsOnModuleCode,
                        principalSchema: "platform",
                        principalTable: "Module",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_ModuleDependency_Module_ModuleCode",
                        column: x => x.ModuleCode,
                        principalSchema: "platform",
                        principalTable: "Module",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "Permission",
                schema: "platform",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ModuleCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NameKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    IsSensitive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permission", x => x.Code);
                    table.ForeignKey(
                        name: "FK_Permission_Module_ModuleCode",
                        column: x => x.ModuleCode,
                        principalSchema: "platform",
                        principalTable: "Module",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "RoleClaim",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoleClaim", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RoleClaim_Role_RoleId",
                        column: x => x.RoleId,
                        principalSchema: "identity",
                        principalTable: "Role",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "UserClaim",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserClaim", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserClaim_User_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "User",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "UserLogin",
                schema: "identity",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ProviderKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserLogin", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_UserLogin_User_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "User",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "UserRole",
                schema: "identity",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserRole", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_UserRole_Role_RoleId",
                        column: x => x.RoleId,
                        principalSchema: "identity",
                        principalTable: "Role",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_UserRole_User_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "User",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "UserToken",
                schema: "identity",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LoginProvider = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserToken", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_UserToken_User_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "User",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Activity",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TaxNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CountryCode = table.Column<string>(type: "char(2)", maxLength: 256, nullable: false),
                    CurrencyCode = table.Column<string>(type: "char(3)", maxLength: 256, nullable: false),
                    TimeZone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DefaultCulture = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StatusReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ExportWindowEndsAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ArchivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    TrialUsedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Activity", x => x.Id);
                    table.CheckConstraint("CK_Activity_StatusReason", "[Status] NOT IN ('Rejected','Suspended','Cancelled') OR [StatusReason] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_Activity_Country_CountryCode",
                        column: x => x.CountryCode,
                        principalSchema: "platform",
                        principalTable: "Country",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_Activity_Currency_CurrencyCode",
                        column: x => x.CurrencyCode,
                        principalSchema: "platform",
                        principalTable: "Currency",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "ActivityMembership",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsOwner = table.Column<bool>(type: "bit", nullable: false),
                    IsPrimaryOwner = table.Column<bool>(type: "bit", nullable: false),
                    BranchScope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    DefaultBranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PermissionVersion = table.Column<int>(type: "int", nullable: false),
                    DeactivatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    DeactivatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityMembership", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ActivityMembership_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ActivityMembership_PrimaryIsOwner", "[IsPrimaryOwner] = 0 OR [IsOwner] = 1");
                    table.ForeignKey(
                        name: "FK_ActivityMembership_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ActivityMembership_User_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "User",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ActivityModule",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ModuleCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityModule", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ActivityModule_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_ActivityModule_OverrideReason", "[Source] <> 'AdminOverride' OR [Reason] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_ActivityModule_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ActivityModule_Module_ModuleCode",
                        column: x => x.ModuleCode,
                        principalSchema: "platform",
                        principalTable: "Module",
                        principalColumn: "Code");
                });

            migrationBuilder.CreateTable(
                name: "Invitation",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    TokenHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    BranchScope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AcceptedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AcceptedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitation", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Invitation_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_Invitation_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Role",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsSystemRole = table.Column<bool>(type: "bit", nullable: false),
                    SystemRoleKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    MaxDiscountPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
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
                    table.PrimaryKey("PK_Role", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_Role_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_Role_MaxDiscount", "[MaxDiscountPercent] IS NULL OR [MaxDiscountPercent] BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_Role_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ActivityMembershipRole",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    AssignedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RemovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RemovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityMembershipRole", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_ActivityMembershipRole_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_ActivityMembershipRole_ActivityMembership_ActivityId_MembershipId",
                        columns: x => new { x.ActivityId, x.MembershipId },
                        principalSchema: "platform",
                        principalTable: "ActivityMembership",
                        principalColumns: new[] { "ActivityId", "Id" });
                    table.ForeignKey(
                        name: "FK_ActivityMembershipRole_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ActivityMembershipRole_Role_ActivityId_RoleId",
                        columns: x => new { x.ActivityId, x.RoleId },
                        principalSchema: "platform",
                        principalTable: "Role",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "InvitationRole",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvitationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvitationRole", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_InvitationRole_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_InvitationRole_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_InvitationRole_Invitation_ActivityId_InvitationId",
                        columns: x => new { x.ActivityId, x.InvitationId },
                        principalSchema: "platform",
                        principalTable: "Invitation",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InvitationRole_Role_ActivityId_RoleId",
                        columns: x => new { x.ActivityId, x.RoleId },
                        principalSchema: "platform",
                        principalTable: "Role",
                        principalColumns: new[] { "ActivityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "RolePermission",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PermissionCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermission", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_RolePermission_ActivityId_Id", x => new { x.ActivityId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_RolePermission_Activity_ActivityId",
                        column: x => x.ActivityId,
                        principalSchema: "platform",
                        principalTable: "Activity",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RolePermission_Permission_PermissionCode",
                        column: x => x.PermissionCode,
                        principalSchema: "platform",
                        principalTable: "Permission",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_RolePermission_Role_ActivityId_RoleId",
                        columns: x => new { x.ActivityId, x.RoleId },
                        principalSchema: "platform",
                        principalTable: "Role",
                        principalColumns: new[] { "ActivityId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Currency",
                columns: new[] { "Code", "DecimalPlaces", "Symbol" },
                values: new object[,]
                {
                    { "AED", (byte)2, "د.إ" },
                    { "BHD", (byte)3, "د.ب" },
                    { "KWD", (byte)3, "د.ك" },
                    { "OMR", (byte)3, "ر.ع." },
                    { "QAR", (byte)2, "ر.ق" },
                    { "SAR", (byte)2, "ر.س" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Module",
                columns: new[] { "Code", "IsCore", "NameKey", "SortOrder" },
                values: new object[,]
                {
                    { "AUDIT", true, "Modules.AUDIT", 50 },
                    { "BRANCHES", true, "Modules.BRANCHES", 30 },
                    { "CUSTOMERS", false, "Modules.CUSTOMERS", 110 },
                    { "EXPENSES", false, "Modules.EXPENSES", 510 },
                    { "INVENTORY", false, "Modules.INVENTORY", 300 },
                    { "ONLINE_PAYMENTS", false, "Modules.ONLINE_PAYMENTS", 520 },
                    { "PAYMENTS", false, "Modules.PAYMENTS", 500 },
                    { "PLATFORM", true, "Modules.PLATFORM", 10 },
                    { "POS", false, "Modules.POS", 600 },
                    { "PRODUCTS", false, "Modules.PRODUCTS", 100 },
                    { "PURCHASES", false, "Modules.PURCHASES", 400 },
                    { "REPORTS", false, "Modules.REPORTS", 700 },
                    { "SALES", false, "Modules.SALES", 200 },
                    { "SALES_ORDERS", false, "Modules.SALES_ORDERS", 210 },
                    { "SETTINGS", true, "Modules.SETTINGS", 40 },
                    { "SUPPLIERS", false, "Modules.SUPPLIERS", 120 },
                    { "TAXES", false, "Modules.TAXES", 130 },
                    { "USERS", true, "Modules.USERS", 20 }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Country",
                columns: new[] { "Code", "DefaultCurrencyCode", "DefaultTimeZone", "NameKey" },
                values: new object[,]
                {
                    { "AE", "AED", "Asia/Dubai", "Countries.AE" },
                    { "BH", "BHD", "Asia/Bahrain", "Countries.BH" },
                    { "KW", "KWD", "Asia/Kuwait", "Countries.KW" },
                    { "OM", "OMR", "Asia/Muscat", "Countries.OM" },
                    { "QA", "QAR", "Asia/Qatar", "Countries.QA" },
                    { "SA", "SAR", "Asia/Riyadh", "Countries.SA" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "ModuleDependency",
                columns: new[] { "DependsOnModuleCode", "ModuleCode" },
                values: new object[,]
                {
                    { "PAYMENTS", "EXPENSES" },
                    { "PRODUCTS", "INVENTORY" },
                    { "PAYMENTS", "ONLINE_PAYMENTS" },
                    { "SALES", "ONLINE_PAYMENTS" },
                    { "PAYMENTS", "POS" },
                    { "SALES", "POS" },
                    { "PRODUCTS", "PURCHASES" },
                    { "SUPPLIERS", "PURCHASES" },
                    { "TAXES", "PURCHASES" },
                    { "CUSTOMERS", "SALES" },
                    { "PRODUCTS", "SALES" },
                    { "TAXES", "SALES" },
                    { "SALES", "SALES_ORDERS" }
                });

            migrationBuilder.InsertData(
                schema: "platform",
                table: "Permission",
                columns: new[] { "Code", "IsSensitive", "ModuleCode", "NameKey" },
                values: new object[,]
                {
                    { "Accounts.Manage", true, "PAYMENTS", "Permissions.Accounts.Manage" },
                    { "Accounts.View", false, "PAYMENTS", "Permissions.Accounts.View" },
                    { "Activity.Edit", false, "PLATFORM", "Permissions.Activity.Edit" },
                    { "Activity.View", false, "PLATFORM", "Permissions.Activity.View" },
                    { "Audit.View", true, "AUDIT", "Permissions.Audit.View" },
                    { "Branches.Manage", false, "BRANCHES", "Permissions.Branches.Manage" },
                    { "Branches.View", false, "BRANCHES", "Permissions.Branches.View" },
                    { "CreditNotes.Issue", true, "SALES", "Permissions.CreditNotes.Issue" },
                    { "CreditNotes.View", false, "SALES", "Permissions.CreditNotes.View" },
                    { "CustomerCredit.Apply", false, "SALES", "Permissions.CustomerCredit.Apply" },
                    { "Customers.Manage", false, "CUSTOMERS", "Permissions.Customers.Manage" },
                    { "Customers.ManageCreditLimit", true, "CUSTOMERS", "Permissions.Customers.ManageCreditLimit" },
                    { "Customers.View", false, "CUSTOMERS", "Permissions.Customers.View" },
                    { "Dashboard.View", false, "REPORTS", "Permissions.Dashboard.View" },
                    { "Data.Export", true, "PLATFORM", "Permissions.Data.Export" },
                    { "Expenses.Manage", false, "EXPENSES", "Permissions.Expenses.Manage" },
                    { "Expenses.View", false, "EXPENSES", "Permissions.Expenses.View" },
                    { "Income.Manage", false, "EXPENSES", "Permissions.Income.Manage" },
                    { "Income.View", false, "EXPENSES", "Permissions.Income.View" },
                    { "Inventory.Adjust", false, "INVENTORY", "Permissions.Inventory.Adjust" },
                    { "Inventory.AllowNegative", true, "INVENTORY", "Permissions.Inventory.AllowNegative" },
                    { "Inventory.Approve", true, "INVENTORY", "Permissions.Inventory.Approve" },
                    { "Inventory.Count", false, "INVENTORY", "Permissions.Inventory.Count" },
                    { "Inventory.OpeningBalance", true, "INVENTORY", "Permissions.Inventory.OpeningBalance" },
                    { "Inventory.Transfer", false, "INVENTORY", "Permissions.Inventory.Transfer" },
                    { "Inventory.View", false, "INVENTORY", "Permissions.Inventory.View" },
                    { "Inventory.ViewValuation", true, "INVENTORY", "Permissions.Inventory.ViewValuation" },
                    { "Invoices.Cancel", true, "SALES", "Permissions.Invoices.Cancel" },
                    { "Invoices.Create", false, "SALES", "Permissions.Invoices.Create" },
                    { "Invoices.Discount", true, "SALES", "Permissions.Invoices.Discount" },
                    { "Invoices.EditPrice", false, "SALES", "Permissions.Invoices.EditPrice" },
                    { "Invoices.Issue", false, "SALES", "Permissions.Invoices.Issue" },
                    { "Invoices.OverrideCreditLimit", true, "SALES", "Permissions.Invoices.OverrideCreditLimit" },
                    { "Invoices.View", false, "SALES", "Permissions.Invoices.View" },
                    { "OnlinePayments.Initiate", false, "ONLINE_PAYMENTS", "Permissions.OnlinePayments.Initiate" },
                    { "OnlinePayments.ManageGateway", true, "ONLINE_PAYMENTS", "Permissions.OnlinePayments.ManageGateway" },
                    { "OnlinePayments.Refund", true, "ONLINE_PAYMENTS", "Permissions.OnlinePayments.Refund" },
                    { "OnlinePayments.View", false, "ONLINE_PAYMENTS", "Permissions.OnlinePayments.View" },
                    { "Payments.Allocate", false, "PAYMENTS", "Permissions.Payments.Allocate" },
                    { "Payments.Disburse", false, "PAYMENTS", "Permissions.Payments.Disburse" },
                    { "Payments.Receive", false, "PAYMENTS", "Permissions.Payments.Receive" },
                    { "Payments.Refund", true, "PAYMENTS", "Permissions.Payments.Refund" },
                    { "Payments.View", false, "PAYMENTS", "Permissions.Payments.View" },
                    { "Payments.Void", true, "PAYMENTS", "Permissions.Payments.Void" },
                    { "Pos.Use", false, "POS", "Permissions.Pos.Use" },
                    { "Products.Manage", false, "PRODUCTS", "Permissions.Products.Manage" },
                    { "Products.ManagePrices", false, "PRODUCTS", "Permissions.Products.ManagePrices" },
                    { "Products.View", false, "PRODUCTS", "Permissions.Products.View" },
                    { "Products.ViewCost", true, "PRODUCTS", "Permissions.Products.ViewCost" },
                    { "PurchaseInvoices.Manage", false, "PURCHASES", "Permissions.PurchaseInvoices.Manage" },
                    { "PurchaseInvoices.Post", false, "PURCHASES", "Permissions.PurchaseInvoices.Post" },
                    { "PurchaseInvoices.View", false, "PURCHASES", "Permissions.PurchaseInvoices.View" },
                    { "PurchaseOrders.Approve", false, "PURCHASES", "Permissions.PurchaseOrders.Approve" },
                    { "PurchaseOrders.Manage", false, "PURCHASES", "Permissions.PurchaseOrders.Manage" },
                    { "PurchaseOrders.View", false, "PURCHASES", "Permissions.PurchaseOrders.View" },
                    { "PurchaseReturns.Manage", false, "PURCHASES", "Permissions.PurchaseReturns.Manage" },
                    { "PurchaseReturns.Post", false, "PURCHASES", "Permissions.PurchaseReturns.Post" },
                    { "Reports.Export", false, "REPORTS", "Permissions.Reports.Export" },
                    { "Reports.Finance", true, "REPORTS", "Permissions.Reports.Finance" },
                    { "Reports.Inventory", false, "REPORTS", "Permissions.Reports.Inventory" },
                    { "Reports.Purchases", false, "REPORTS", "Permissions.Reports.Purchases" },
                    { "Reports.Sales", false, "REPORTS", "Permissions.Reports.Sales" },
                    { "Reports.Tax", true, "REPORTS", "Permissions.Reports.Tax" },
                    { "Returns.Create", false, "SALES", "Permissions.Returns.Create" },
                    { "Returns.Post", false, "SALES", "Permissions.Returns.Post" },
                    { "Roles.Manage", true, "USERS", "Permissions.Roles.Manage" },
                    { "Roles.View", false, "USERS", "Permissions.Roles.View" },
                    { "SalesOrders.Confirm", false, "SALES_ORDERS", "Permissions.SalesOrders.Confirm" },
                    { "SalesOrders.Manage", false, "SALES_ORDERS", "Permissions.SalesOrders.Manage" },
                    { "SalesOrders.View", false, "SALES_ORDERS", "Permissions.SalesOrders.View" },
                    { "Settings.Manage", true, "SETTINGS", "Permissions.Settings.Manage" },
                    { "Settings.View", false, "SETTINGS", "Permissions.Settings.View" },
                    { "Subscription.View", false, "PLATFORM", "Permissions.Subscription.View" },
                    { "Suppliers.Manage", false, "SUPPLIERS", "Permissions.Suppliers.Manage" },
                    { "Suppliers.View", false, "SUPPLIERS", "Permissions.Suppliers.View" },
                    { "Taxes.Manage", true, "TAXES", "Permissions.Taxes.Manage" },
                    { "Taxes.View", false, "TAXES", "Permissions.Taxes.View" },
                    { "Users.Manage", true, "USERS", "Permissions.Users.Manage" },
                    { "Users.View", false, "USERS", "Permissions.Users.View" },
                    { "Warehouses.Manage", false, "BRANCHES", "Permissions.Warehouses.Manage" },
                    { "Warehouses.View", false, "BRANCHES", "Permissions.Warehouses.View" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Activity_CountryCode",
                schema: "platform",
                table: "Activity",
                column: "CountryCode");

            migrationBuilder.CreateIndex(
                name: "IX_Activity_CurrencyCode",
                schema: "platform",
                table: "Activity",
                column: "CurrencyCode");

            migrationBuilder.CreateIndex(
                name: "IX_Activity_RegistrationNumber",
                schema: "platform",
                table: "Activity",
                column: "RegistrationNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityMembership_ActivityId",
                schema: "platform",
                table: "ActivityMembership",
                column: "ActivityId",
                unique: true,
                filter: "[IsPrimaryOwner] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityMembership_ActivityId_UserId",
                schema: "platform",
                table: "ActivityMembership",
                columns: new[] { "ActivityId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityMembership_UserId",
                schema: "platform",
                table: "ActivityMembership",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityMembershipRole_ActivityId_MembershipId_RoleId",
                schema: "platform",
                table: "ActivityMembershipRole",
                columns: new[] { "ActivityId", "MembershipId", "RoleId" },
                unique: true,
                filter: "[RemovedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityMembershipRole_ActivityId_RoleId",
                schema: "platform",
                table: "ActivityMembershipRole",
                columns: new[] { "ActivityId", "RoleId" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityModule_ActivityId_ModuleCode",
                schema: "platform",
                table: "ActivityModule",
                columns: new[] { "ActivityId", "ModuleCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityModule_ModuleCode",
                schema: "platform",
                table: "ActivityModule",
                column: "ModuleCode");

            migrationBuilder.CreateIndex(
                name: "IX_Country_DefaultCurrencyCode",
                schema: "platform",
                table: "Country",
                column: "DefaultCurrencyCode");

            migrationBuilder.CreateIndex(
                name: "IX_Invitation_ActivityId_Email",
                schema: "platform",
                table: "Invitation",
                columns: new[] { "ActivityId", "Email" },
                unique: true,
                filter: "[Status] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_Invitation_TokenHash",
                schema: "platform",
                table: "Invitation",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvitationRole_ActivityId_InvitationId_RoleId",
                schema: "platform",
                table: "InvitationRole",
                columns: new[] { "ActivityId", "InvitationId", "RoleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvitationRole_ActivityId_RoleId",
                schema: "platform",
                table: "InvitationRole",
                columns: new[] { "ActivityId", "RoleId" });

            migrationBuilder.CreateIndex(
                name: "IX_ModuleDependency_DependsOnModuleCode",
                schema: "platform",
                table: "ModuleDependency",
                column: "DependsOnModuleCode");

            migrationBuilder.CreateIndex(
                name: "IX_Permission_ModuleCode",
                schema: "platform",
                table: "Permission",
                column: "ModuleCode");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                schema: "identity",
                table: "Role",
                column: "NormalizedName",
                unique: true,
                filter: "[NormalizedName] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Role_ActivityId_Code",
                schema: "platform",
                table: "Role",
                columns: new[] { "ActivityId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Role_ActivityId_SystemRoleKey",
                schema: "platform",
                table: "Role",
                columns: new[] { "ActivityId", "SystemRoleKey" },
                unique: true,
                filter: "[SystemRoleKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoleClaim_RoleId",
                schema: "identity",
                table: "RoleClaim",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_RolePermission_ActivityId_RoleId_PermissionCode",
                schema: "platform",
                table: "RolePermission",
                columns: new[] { "ActivityId", "RoleId", "PermissionCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RolePermission_PermissionCode",
                schema: "platform",
                table: "RolePermission",
                column: "PermissionCode");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                schema: "identity",
                table: "User",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                schema: "identity",
                table: "User",
                column: "NormalizedUserName",
                unique: true,
                filter: "[NormalizedUserName] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UserClaim_UserId",
                schema: "identity",
                table: "UserClaim",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserLogin_UserId",
                schema: "identity",
                table: "UserLogin",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserRole_RoleId",
                schema: "identity",
                table: "UserRole",
                column: "RoleId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivityMembershipRole",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "ActivityModule",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "InvitationRole",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "ModuleDependency",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "RoleClaim",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "RolePermission",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "UserClaim",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "UserLogin",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "UserRole",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "UserToken",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "ActivityMembership",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Invitation",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Permission",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Role",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Role",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "User",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "Module",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Activity",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Country",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Currency",
                schema: "platform");
        }
    }
}
