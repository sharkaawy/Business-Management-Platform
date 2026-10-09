using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Reports;

/// <summary>The money figures of the dashboard: this month's sales, what is owed to and by the business, the cash on hand, and what needs attention.</summary>
public sealed record FinanceSnapshotQuery : IQuery<Result<FinanceSnapshot>>;

public sealed record TopCustomer(Guid CustomerId, string Name, int Invoices, decimal Total);

public sealed record FinanceSnapshot(
    DateOnly Today,
    DateOnly MonthStart,
    int MonthInvoices,
    decimal MonthSales,
    decimal MonthSalesTax,
    decimal Receivables,
    int OverdueInvoices,
    decimal OverdueReceivables,
    decimal Payables,
    decimal CashBalance,
    decimal BankBalance,
    decimal MonthExpenses,
    decimal MonthIncome,
    int PendingOnlinePayments,
    IReadOnlyList<TopCustomer> TopCustomers);

/// <summary>
/// Read model for the dashboard. A handful of narrow queries, each a projection of a few columns (R20): the number of SQL commands does not depend
/// on how many documents there are. Branch scope applies through the query filters, so a member sees the figures of their own branches.
/// </summary>
[RequiresPermission(Permissions.Dashboard.View)]
[RequiresModule(ModuleCodes.Reports)]
public sealed class FinanceSnapshotHandler(IAppDbContext db, ITenantContext tenant, IClock clock) : IHandler<FinanceSnapshotQuery, Result<FinanceSnapshot>>
{
    public async Task<Result<FinanceSnapshot>> HandleAsync(FinanceSnapshotQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var live = new[] { SalesInvoiceStatus.Issued, SalesInvoiceStatus.PartiallyPaid, SalesInvoiceStatus.Paid };
        var open = new[] { SalesInvoiceStatus.Issued, SalesInvoiceStatus.PartiallyPaid };

        var month = await db.Set<SalesInvoice>().AsNoTracking()
            .Where(i => live.Contains(i.Status) && i.InvoiceDate >= monthStart && i.InvoiceDate <= today)
            .Select(i => new { i.CustomerId, i.CustomerName, i.Total, i.TaxTotal })
            .ToListAsync(cancellationToken);
        var owed = await db.Set<SalesInvoice>().AsNoTracking()
            .Where(i => open.Contains(i.Status))
            .Select(i => new { i.Total, i.PaidAmount, i.CreditedAmount, i.DueDate })
            .ToListAsync(cancellationToken);
        var owing = await db.Set<PurchaseInvoice>().AsNoTracking()
            .Where(i => i.Status == PurchaseInvoiceStatus.Posted)
            .Select(i => new { i.Total, i.PaidAmount, i.CreditedAmount })
            .ToListAsync(cancellationToken);
        var accounts = await db.Set<FinancialAccount>().AsNoTracking()
            .Where(a => a.Status == RecordStatus.Active)
            .Select(a => new { a.AccountType, a.CurrentBalance })
            .ToListAsync(cancellationToken);
        var expenses = await db.Set<Expense>().AsNoTracking()
            .Where(e => e.Status == CashDocumentStatus.Posted && e.DocumentDate >= monthStart && e.DocumentDate <= today)
            .Select(e => e.Total)
            .ToListAsync(cancellationToken);
        var income = await db.Set<Income>().AsNoTracking()
            .Where(e => e.Status == CashDocumentStatus.Posted && e.DocumentDate >= monthStart && e.DocumentDate <= today)
            .Select(e => e.Total)
            .ToListAsync(cancellationToken);
        var pending = await db.Set<OnlinePaymentTransaction>().AsNoTracking()
            .CountAsync(t => t.Status == OnlinePaymentStatus.Initiated || t.Status == OnlinePaymentStatus.Pending, cancellationToken);

        var receivable = owed.Select(i => (Balance: (i.Total - i.PaidAmount - i.CreditedAmount).Amount, i.DueDate)).Where(i => i.Balance > 0).ToList();
        var overdue = receivable.Where(i => i.DueDate < today).ToList();
        var top = month
            .GroupBy(i => (i.CustomerId, Name: i.CustomerName ?? string.Empty))
            .Select(g => new TopCustomer(g.Key.CustomerId, g.Key.Name, g.Count(), g.Sum(i => i.Total.Amount)))
            .OrderByDescending(c => c.Total)
            .Take(5)
            .ToList();

        return new FinanceSnapshot(
            today, monthStart, month.Count, month.Sum(i => i.Total.Amount), month.Sum(i => i.TaxTotal.Amount),
            receivable.Sum(i => i.Balance), overdue.Count, overdue.Sum(i => i.Balance),
            owing.Sum(i => (i.Total - i.PaidAmount - i.CreditedAmount).Amount),
            accounts.Where(a => a.AccountType == FinancialAccountType.Cash).Sum(a => a.CurrentBalance.Amount),
            accounts.Where(a => a.AccountType == FinancialAccountType.Bank).Sum(a => a.CurrentBalance.Amount),
            expenses.Sum(e => e.Amount), income.Sum(e => e.Amount), pending, top);
    }
}
