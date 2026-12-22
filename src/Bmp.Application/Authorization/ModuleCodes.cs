namespace Bmp.Application.Authorization;

/// <summary>Module catalogue (docs/Modules.md §1). Seeds platform.Module and platform.ModuleDependency.</summary>
public static class ModuleCodes
{
    public const string Platform = "PLATFORM";
    public const string Users = "USERS";
    public const string Branches = "BRANCHES";
    public const string Settings = "SETTINGS";
    public const string Audit = "AUDIT";
    public const string Products = "PRODUCTS";
    public const string Customers = "CUSTOMERS";
    public const string Suppliers = "SUPPLIERS";
    public const string Taxes = "TAXES";
    public const string Sales = "SALES";
    public const string SalesOrders = "SALES_ORDERS";
    public const string Inventory = "INVENTORY";
    public const string Purchases = "PURCHASES";
    public const string Payments = "PAYMENTS";
    public const string Expenses = "EXPENSES";
    public const string OnlinePayments = "ONLINE_PAYMENTS";
    public const string Pos = "POS";
    public const string Hr = "HR";
    public const string Reports = "REPORTS";

    public static IReadOnlyList<ModuleDefinition> All { get; } =
    [
        new(Platform, IsCore: true, SortOrder: 10, DependsOn: []),
        new(Users, IsCore: true, SortOrder: 20, DependsOn: []),
        new(Branches, IsCore: true, SortOrder: 30, DependsOn: []),
        new(Settings, IsCore: true, SortOrder: 40, DependsOn: []),
        new(Audit, IsCore: true, SortOrder: 50, DependsOn: []),
        new(Products, IsCore: false, SortOrder: 100, DependsOn: []),
        new(Customers, IsCore: false, SortOrder: 110, DependsOn: []),
        new(Suppliers, IsCore: false, SortOrder: 120, DependsOn: []),
        new(Taxes, IsCore: false, SortOrder: 130, DependsOn: []),
        new(Sales, IsCore: false, SortOrder: 200, DependsOn: [Customers, Products, Taxes]),
        new(SalesOrders, IsCore: false, SortOrder: 210, DependsOn: [Sales]),
        new(Inventory, IsCore: false, SortOrder: 300, DependsOn: [Products]),
        new(Purchases, IsCore: false, SortOrder: 400, DependsOn: [Suppliers, Products, Taxes]),
        new(Payments, IsCore: false, SortOrder: 500, DependsOn: []),
        new(Expenses, IsCore: false, SortOrder: 510, DependsOn: [Payments]),
        new(OnlinePayments, IsCore: false, SortOrder: 520, DependsOn: [Payments, Sales]),
        new(Pos, IsCore: false, SortOrder: 600, DependsOn: [Sales, Payments]),
        new(Hr, IsCore: false, SortOrder: 650, DependsOn: [Expenses]),
        new(Reports, IsCore: false, SortOrder: 700, DependsOn: []),
    ];
}

public sealed record ModuleDefinition(string Code, bool IsCore, int SortOrder, IReadOnlyList<string> DependsOn)
{
    public string NameKey => $"Modules.{Code}";
}

public sealed record PermissionDefinition(string Code, string ModuleCode, bool IsSensitive)
{
    public string NameKey => $"Permissions.{Code}";
}

/// <summary>The handler needs this permission (ROL-6, Architecture §5.2). Checked by the pipeline and by endpoint policies.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class RequiresPermissionAttribute(string permission) : Attribute
{
    public string Permission { get; } = permission;
}

/// <summary>The handler needs only an authenticated member of the current Activity (no specific permission).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class AnyAuthenticatedMemberAttribute : Attribute;

/// <summary>The handler is for the Identity role <c>PlatformAdmin</c> and runs without a tenant (P-3, AR-23).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class PlatformAdminOnlyAttribute : Attribute;

/// <summary>The handler is for a user who is signed in but not yet inside an Activity (register, accept invite, switch).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class AuthenticatedUserAttribute : Attribute;

/// <summary>The handler runs only while this module is enabled for the Activity; otherwise <c>MODULE_DISABLED</c> (ROL-2, PLN-6, M-3).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequiresModuleAttribute(string module) : Attribute
{
    public string Module { get; } = module;
}

/// <summary>The handler is still allowed while the Activity is suspended: exports and the like (ACT-6).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class AllowWhenSuspendedAttribute : Attribute;

/// <summary>The handler is allowed while the Activity is pending approval: profile and settings only (ACT-4).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class AllowWhenPendingAttribute : Attribute;

/// <summary>Policy names for host endpoints: <c>.RequireAuthorization(PolicyNames.Permission(...))</c> (defence in depth, R4).</summary>
public static class PolicyNames
{
    /// <summary>The Identity role <c>PlatformAdmin</c> (P-3).</summary>
    public const string PlatformAdmin = "platform-admin";

    public static string Permission(string permission) => "perm:" + permission;

    public static string Module(string module) => "module:" + module;
}
