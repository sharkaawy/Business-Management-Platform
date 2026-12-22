// Source of truth for permission codes (docs/Permissions.md §2). Seeds platform.Permission and is read by
// [RequiresPermission]. A test asserts this list and the document stay identical.
namespace Bmp.Application.Authorization;

public static class Permissions
{
    public static class Activity
    {
        public const string View = "Activity.View";
        public const string Edit = "Activity.Edit";
    }

    public static class Subscription
    {
        public const string View = "Subscription.View";
    }

    public static class Data
    {
        public const string Export = "Data.Export";
    }

    public static class Users
    {
        public const string View = "Users.View";
        public const string Manage = "Users.Manage";
    }

    public static class Roles
    {
        public const string View = "Roles.View";
        public const string Manage = "Roles.Manage";
    }

    public static class Branches
    {
        public const string View = "Branches.View";
        public const string Manage = "Branches.Manage";
    }

    public static class Warehouses
    {
        public const string View = "Warehouses.View";
        public const string Manage = "Warehouses.Manage";
    }

    public static class Settings
    {
        public const string View = "Settings.View";
        public const string Manage = "Settings.Manage";
    }

    public static class Audit
    {
        public const string View = "Audit.View";
    }

    public static class Products
    {
        public const string View = "Products.View";
        public const string Manage = "Products.Manage";
        public const string ManagePrices = "Products.ManagePrices";
        public const string ViewCost = "Products.ViewCost";
    }

    public static class Customers
    {
        public const string View = "Customers.View";
        public const string Manage = "Customers.Manage";
        public const string ManageCreditLimit = "Customers.ManageCreditLimit";
    }

    public static class Suppliers
    {
        public const string View = "Suppliers.View";
        public const string Manage = "Suppliers.Manage";
    }

    public static class Taxes
    {
        public const string View = "Taxes.View";
        public const string Manage = "Taxes.Manage";
    }

    public static class Invoices
    {
        public const string View = "Invoices.View";
        public const string Create = "Invoices.Create";
        public const string Issue = "Invoices.Issue";
        public const string Cancel = "Invoices.Cancel";
        public const string EditPrice = "Invoices.EditPrice";
        public const string Discount = "Invoices.Discount";
        public const string OverrideCreditLimit = "Invoices.OverrideCreditLimit";
    }

    public static class Returns
    {
        public const string Create = "Returns.Create";
        public const string Post = "Returns.Post";
    }

    public static class CreditNotes
    {
        public const string View = "CreditNotes.View";
        public const string Issue = "CreditNotes.Issue";
    }

    public static class CustomerCredit
    {
        public const string Apply = "CustomerCredit.Apply";
    }

    public static class SalesOrders
    {
        public const string View = "SalesOrders.View";
        public const string Manage = "SalesOrders.Manage";
        public const string Confirm = "SalesOrders.Confirm";
    }

    public static class Pos
    {
        public const string Use = "Pos.Use";
    }

    public static class Inventory
    {
        public const string View = "Inventory.View";
        public const string ViewValuation = "Inventory.ViewValuation";
        public const string Transfer = "Inventory.Transfer";
        public const string Adjust = "Inventory.Adjust";
        public const string Count = "Inventory.Count";
        public const string Approve = "Inventory.Approve";
        public const string OpeningBalance = "Inventory.OpeningBalance";
        public const string AllowNegative = "Inventory.AllowNegative";
    }

    public static class PurchaseOrders
    {
        public const string View = "PurchaseOrders.View";
        public const string Manage = "PurchaseOrders.Manage";
        public const string Approve = "PurchaseOrders.Approve";
    }

    public static class PurchaseInvoices
    {
        public const string View = "PurchaseInvoices.View";
        public const string Manage = "PurchaseInvoices.Manage";
        public const string Post = "PurchaseInvoices.Post";
    }

    public static class PurchaseReturns
    {
        public const string Manage = "PurchaseReturns.Manage";
        public const string Post = "PurchaseReturns.Post";
    }

    public static class Payments
    {
        public const string View = "Payments.View";
        public const string Receive = "Payments.Receive";
        public const string Disburse = "Payments.Disburse";
        public const string Allocate = "Payments.Allocate";
        public const string Refund = "Payments.Refund";
        public const string Void = "Payments.Void";
    }

    public static class Accounts
    {
        public const string View = "Accounts.View";
        public const string Manage = "Accounts.Manage";
    }

    public static class Expenses
    {
        public const string View = "Expenses.View";
        public const string Manage = "Expenses.Manage";
    }

    public static class Income
    {
        public const string View = "Income.View";
        public const string Manage = "Income.Manage";
    }

    public static class OnlinePayments
    {
        public const string View = "OnlinePayments.View";
        public const string Initiate = "OnlinePayments.Initiate";
        public const string ManageGateway = "OnlinePayments.ManageGateway";
        public const string Refund = "OnlinePayments.Refund";
    }

    public static class Employees
    {
        public const string View = "Employees.View";
        public const string Manage = "Employees.Manage";
    }

    public static class Leaves
    {
        public const string View = "Leaves.View";
        public const string Manage = "Leaves.Manage";
        public const string Approve = "Leaves.Approve";
    }

    public static class Attendance
    {
        public const string View = "Attendance.View";
        public const string Manage = "Attendance.Manage";
    }

    public static class Payroll
    {
        public const string View = "Payroll.View";
        public const string Manage = "Payroll.Manage";
        public const string Approve = "Payroll.Approve";
    }

    public static class Dashboard
    {
        public const string View = "Dashboard.View";
    }

    public static class Reports
    {
        public const string Sales = "Reports.Sales";
        public const string Purchases = "Reports.Purchases";
        public const string Inventory = "Reports.Inventory";
        public const string Finance = "Reports.Finance";
        public const string Tax = "Reports.Tax";
        public const string Export = "Reports.Export";
    }

    /// <summary>Every permission with its module (ROL-2) and sensitivity (ROL-4).</summary>
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(Activity.View, ModuleCodes.Platform, false),
        new(Activity.Edit, ModuleCodes.Platform, false),
        new(Subscription.View, ModuleCodes.Platform, false),
        new(Data.Export, ModuleCodes.Platform, true),
        new(Users.View, ModuleCodes.Users, false),
        new(Users.Manage, ModuleCodes.Users, true),
        new(Roles.View, ModuleCodes.Users, false),
        new(Roles.Manage, ModuleCodes.Users, true),
        new(Branches.View, ModuleCodes.Branches, false),
        new(Branches.Manage, ModuleCodes.Branches, false),
        new(Warehouses.View, ModuleCodes.Branches, false),
        new(Warehouses.Manage, ModuleCodes.Branches, false),
        new(Settings.View, ModuleCodes.Settings, false),
        new(Settings.Manage, ModuleCodes.Settings, true),
        new(Audit.View, ModuleCodes.Audit, true),
        new(Products.View, ModuleCodes.Products, false),
        new(Products.Manage, ModuleCodes.Products, false),
        new(Products.ManagePrices, ModuleCodes.Products, false),
        new(Products.ViewCost, ModuleCodes.Products, true),
        new(Customers.View, ModuleCodes.Customers, false),
        new(Customers.Manage, ModuleCodes.Customers, false),
        new(Customers.ManageCreditLimit, ModuleCodes.Customers, true),
        new(Suppliers.View, ModuleCodes.Suppliers, false),
        new(Suppliers.Manage, ModuleCodes.Suppliers, false),
        new(Taxes.View, ModuleCodes.Taxes, false),
        new(Taxes.Manage, ModuleCodes.Taxes, true),
        new(Invoices.View, ModuleCodes.Sales, false),
        new(Invoices.Create, ModuleCodes.Sales, false),
        new(Invoices.Issue, ModuleCodes.Sales, false),
        new(Invoices.Cancel, ModuleCodes.Sales, true),
        new(Invoices.EditPrice, ModuleCodes.Sales, false),
        new(Invoices.Discount, ModuleCodes.Sales, true),
        new(Invoices.OverrideCreditLimit, ModuleCodes.Sales, true),
        new(Returns.Create, ModuleCodes.Sales, false),
        new(Returns.Post, ModuleCodes.Sales, false),
        new(CreditNotes.View, ModuleCodes.Sales, false),
        new(CreditNotes.Issue, ModuleCodes.Sales, true),
        new(CustomerCredit.Apply, ModuleCodes.Sales, false),
        new(SalesOrders.View, ModuleCodes.SalesOrders, false),
        new(SalesOrders.Manage, ModuleCodes.SalesOrders, false),
        new(SalesOrders.Confirm, ModuleCodes.SalesOrders, false),
        new(Pos.Use, ModuleCodes.Pos, false),
        new(Inventory.View, ModuleCodes.Inventory, false),
        new(Inventory.ViewValuation, ModuleCodes.Inventory, true),
        new(Inventory.Transfer, ModuleCodes.Inventory, false),
        new(Inventory.Adjust, ModuleCodes.Inventory, false),
        new(Inventory.Count, ModuleCodes.Inventory, false),
        new(Inventory.Approve, ModuleCodes.Inventory, true),
        new(Inventory.OpeningBalance, ModuleCodes.Inventory, true),
        new(Inventory.AllowNegative, ModuleCodes.Inventory, true),
        new(PurchaseOrders.View, ModuleCodes.Purchases, false),
        new(PurchaseOrders.Manage, ModuleCodes.Purchases, false),
        new(PurchaseOrders.Approve, ModuleCodes.Purchases, false),
        new(PurchaseInvoices.View, ModuleCodes.Purchases, false),
        new(PurchaseInvoices.Manage, ModuleCodes.Purchases, false),
        new(PurchaseInvoices.Post, ModuleCodes.Purchases, false),
        new(PurchaseReturns.Manage, ModuleCodes.Purchases, false),
        new(PurchaseReturns.Post, ModuleCodes.Purchases, false),
        new(Payments.View, ModuleCodes.Payments, false),
        new(Payments.Receive, ModuleCodes.Payments, false),
        new(Payments.Disburse, ModuleCodes.Payments, false),
        new(Payments.Allocate, ModuleCodes.Payments, false),
        new(Payments.Refund, ModuleCodes.Payments, true),
        new(Payments.Void, ModuleCodes.Payments, true),
        new(Accounts.View, ModuleCodes.Payments, false),
        new(Accounts.Manage, ModuleCodes.Payments, true),
        new(Expenses.View, ModuleCodes.Expenses, false),
        new(Expenses.Manage, ModuleCodes.Expenses, false),
        new(Income.View, ModuleCodes.Expenses, false),
        new(Income.Manage, ModuleCodes.Expenses, false),
        new(OnlinePayments.View, ModuleCodes.OnlinePayments, false),
        new(OnlinePayments.Initiate, ModuleCodes.OnlinePayments, false),
        new(OnlinePayments.ManageGateway, ModuleCodes.OnlinePayments, true),
        new(OnlinePayments.Refund, ModuleCodes.OnlinePayments, true),
        new(Employees.View, ModuleCodes.Hr, false),
        new(Employees.Manage, ModuleCodes.Hr, false),
        new(Leaves.View, ModuleCodes.Hr, false),
        new(Leaves.Manage, ModuleCodes.Hr, false),
        new(Leaves.Approve, ModuleCodes.Hr, false),
        new(Attendance.View, ModuleCodes.Hr, false),
        new(Attendance.Manage, ModuleCodes.Hr, false),
        new(Payroll.View, ModuleCodes.Hr, true),
        new(Payroll.Manage, ModuleCodes.Hr, true),
        new(Payroll.Approve, ModuleCodes.Hr, true),
        new(Dashboard.View, ModuleCodes.Reports, false),
        new(Reports.Sales, ModuleCodes.Reports, false),
        new(Reports.Purchases, ModuleCodes.Reports, false),
        new(Reports.Inventory, ModuleCodes.Reports, false),
        new(Reports.Finance, ModuleCodes.Reports, true),
        new(Reports.Tax, ModuleCodes.Reports, true),
        new(Reports.Export, ModuleCodes.Reports, false),
    ];
}
