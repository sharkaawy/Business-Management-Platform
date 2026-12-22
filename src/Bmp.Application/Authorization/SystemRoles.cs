using Bmp.Domain.Platform;

namespace Bmp.Application.Authorization;

/// <summary>One system role template (docs/Permissions.md §3, ROL-2). Copied into every Activity on creation (ACT-2).</summary>
public sealed record SystemRoleDefinition(
    string Key,
    BranchScope DefaultBranchScope,
    decimal? MaxDiscountPercent,
    IReadOnlyList<string> Permissions)
{
    public string NameKey => $"Roles.{Key}";
}

/// <summary>Seed for <c>platform.SystemRoleTemplate</c> and its permissions. A test keeps it equal to the document.</summary>
public static class SystemRoles
{
    public const string Owner = "Owner";
    public const string Manager = "Manager";
    public const string Accountant = "Accountant";
    public const string Sales = "Sales";
    public const string Cashier = "Cashier";
    public const string Storekeeper = "Storekeeper";

    /// <summary>Display names copied onto each Activity's role (editable there). English is the key itself.</summary>
    public static string ArabicName(string key) => key switch
    {
        Owner => "المالك",
        Manager => "المدير",
        Accountant => "المحاسب",
        Sales => "مندوب المبيعات",
        Cashier => "أمين الصندوق",
        Storekeeper => "أمين المخزن",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown system role."),
    };

    /// <summary>Owner holds every permission (Permissions §3); the rest follow the role matrix.</summary>
    public static IReadOnlyList<SystemRoleDefinition> All => _all ??= Build();

    private static IReadOnlyList<SystemRoleDefinition>? _all;

    private static List<SystemRoleDefinition> Build() =>
    [
        new(Owner, BranchScope.All, null, [.. Authorization.Permissions.All.Select(p => p.Code)]),
        new(Manager, BranchScope.All, 20m, ManagerPermissions),
        new(Accountant, BranchScope.All, 0m, AccountantPermissions),
        new(Sales, BranchScope.Assigned, 10m, SalesPermissions),
        new(Cashier, BranchScope.Assigned, 5m, CashierPermissions),
        new(Storekeeper, BranchScope.Assigned, 0m, StorekeeperPermissions),
    ];
    private static readonly string[] ManagerPermissions =
    [
        Permissions.Activity.View,
        Permissions.Activity.Edit,
        Permissions.Users.View,
        Permissions.Users.Manage,
        Permissions.Roles.View,
        Permissions.Branches.View,
        Permissions.Branches.Manage,
        Permissions.Warehouses.View,
        Permissions.Warehouses.Manage,
        Permissions.Settings.View,
        Permissions.Products.View,
        Permissions.Products.Manage,
        Permissions.Products.ManagePrices,
        Permissions.Products.ViewCost,
        Permissions.Customers.View,
        Permissions.Customers.Manage,
        Permissions.Customers.ManageCreditLimit,
        Permissions.Suppliers.View,
        Permissions.Suppliers.Manage,
        Permissions.Taxes.View,
        Permissions.Invoices.View,
        Permissions.Invoices.Create,
        Permissions.Invoices.Issue,
        Permissions.Invoices.Cancel,
        Permissions.Invoices.EditPrice,
        Permissions.Invoices.Discount,
        Permissions.Invoices.OverrideCreditLimit,
        Permissions.Returns.Create,
        Permissions.Returns.Post,
        Permissions.CreditNotes.View,
        Permissions.CreditNotes.Issue,
        Permissions.CustomerCredit.Apply,
        Permissions.SalesOrders.View,
        Permissions.SalesOrders.Manage,
        Permissions.SalesOrders.Confirm,
        Permissions.Pos.Use,
        Permissions.Inventory.View,
        Permissions.Inventory.ViewValuation,
        Permissions.Inventory.Transfer,
        Permissions.Inventory.Adjust,
        Permissions.Inventory.Count,
        Permissions.Inventory.Approve,
        Permissions.PurchaseOrders.View,
        Permissions.PurchaseOrders.Manage,
        Permissions.PurchaseOrders.Approve,
        Permissions.PurchaseInvoices.View,
        Permissions.PurchaseInvoices.Manage,
        Permissions.PurchaseInvoices.Post,
        Permissions.PurchaseReturns.Manage,
        Permissions.PurchaseReturns.Post,
        Permissions.Payments.View,
        Permissions.Payments.Receive,
        Permissions.Payments.Disburse,
        Permissions.Payments.Allocate,
        Permissions.Payments.Refund,
        Permissions.Accounts.View,
        Permissions.Expenses.View,
        Permissions.Expenses.Manage,
        Permissions.Income.View,
        Permissions.Income.Manage,
        Permissions.Employees.View,
        Permissions.Employees.Manage,
        Permissions.Leaves.View,
        Permissions.Leaves.Manage,
        Permissions.Leaves.Approve,
        Permissions.Attendance.View,
        Permissions.Attendance.Manage,
        Permissions.OnlinePayments.View,
        Permissions.OnlinePayments.Initiate,
        Permissions.Dashboard.View,
        Permissions.Reports.Sales,
        Permissions.Reports.Purchases,
        Permissions.Reports.Inventory,
        Permissions.Reports.Finance,
        Permissions.Reports.Export,
    ];

    private static readonly string[] AccountantPermissions =
    [
        Permissions.Activity.View,
        Permissions.Branches.View,
        Permissions.Warehouses.View,
        Permissions.Settings.View,
        Permissions.Products.View,
        Permissions.Products.ViewCost,
        Permissions.Customers.View,
        Permissions.Customers.Manage,
        Permissions.Customers.ManageCreditLimit,
        Permissions.Suppliers.View,
        Permissions.Suppliers.Manage,
        Permissions.Taxes.View,
        Permissions.Taxes.Manage,
        Permissions.Invoices.View,
        Permissions.Invoices.Cancel,
        Permissions.Returns.Post,
        Permissions.CreditNotes.View,
        Permissions.CreditNotes.Issue,
        Permissions.CustomerCredit.Apply,
        Permissions.SalesOrders.View,
        Permissions.Inventory.View,
        Permissions.Inventory.ViewValuation,
        Permissions.Inventory.Approve,
        Permissions.PurchaseOrders.View,
        Permissions.PurchaseInvoices.View,
        Permissions.PurchaseInvoices.Manage,
        Permissions.PurchaseInvoices.Post,
        Permissions.PurchaseReturns.Manage,
        Permissions.PurchaseReturns.Post,
        Permissions.Payments.View,
        Permissions.Payments.Receive,
        Permissions.Payments.Disburse,
        Permissions.Payments.Allocate,
        Permissions.Payments.Refund,
        Permissions.Payments.Void,
        Permissions.Accounts.View,
        Permissions.Accounts.Manage,
        Permissions.Expenses.View,
        Permissions.Expenses.Manage,
        Permissions.Income.View,
        Permissions.Income.Manage,
        Permissions.Employees.View,
        Permissions.Payroll.View,
        Permissions.Payroll.Manage,
        Permissions.Payroll.Approve,
        Permissions.OnlinePayments.View,
        Permissions.OnlinePayments.Initiate,
        Permissions.OnlinePayments.Refund,
        Permissions.Dashboard.View,
        Permissions.Reports.Sales,
        Permissions.Reports.Purchases,
        Permissions.Reports.Inventory,
        Permissions.Reports.Finance,
        Permissions.Reports.Tax,
        Permissions.Reports.Export,
    ];

    private static readonly string[] SalesPermissions =
    [
        Permissions.Activity.View,
        Permissions.Branches.View,
        Permissions.Warehouses.View,
        Permissions.Products.View,
        Permissions.Customers.View,
        Permissions.Customers.Manage,
        Permissions.Taxes.View,
        Permissions.Invoices.View,
        Permissions.Invoices.Create,
        Permissions.Invoices.Issue,
        Permissions.Invoices.EditPrice,
        Permissions.Returns.Create,
        Permissions.Returns.Post,
        Permissions.CreditNotes.View,
        Permissions.CustomerCredit.Apply,
        Permissions.SalesOrders.View,
        Permissions.SalesOrders.Manage,
        Permissions.SalesOrders.Confirm,
        Permissions.Pos.Use,
        Permissions.Inventory.View,
        Permissions.Payments.View,
        Permissions.Payments.Receive,
        Permissions.OnlinePayments.View,
        Permissions.OnlinePayments.Initiate,
        Permissions.Dashboard.View,
        Permissions.Reports.Sales,
    ];

    private static readonly string[] CashierPermissions =
    [
        Permissions.Activity.View,
        Permissions.Branches.View,
        Permissions.Warehouses.View,
        Permissions.Products.View,
        Permissions.Customers.View,
        Permissions.Taxes.View,
        Permissions.Invoices.View,
        Permissions.Invoices.Create,
        Permissions.Invoices.Issue,
        Permissions.Pos.Use,
        Permissions.Inventory.View,
        Permissions.Payments.View,
        Permissions.Payments.Receive,
        Permissions.OnlinePayments.Initiate,
    ];

    private static readonly string[] StorekeeperPermissions =
    [
        Permissions.Activity.View,
        Permissions.Branches.View,
        Permissions.Warehouses.View,
        Permissions.Warehouses.Manage,
        Permissions.Products.View,
        Permissions.Products.Manage,
        Permissions.Suppliers.View,
        Permissions.SalesOrders.View,
        Permissions.Inventory.View,
        Permissions.Inventory.Transfer,
        Permissions.Inventory.Adjust,
        Permissions.Inventory.Count,
        Permissions.PurchaseOrders.View,
        Permissions.Dashboard.View,
        Permissions.Reports.Inventory,
    ];
}
