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

namespace Bmp.Application.Finance;

public enum AgeingKind
{
    /// <summary>What customers owe us (open sales invoices).</summary>
    Receivables,

    /// <summary>What we owe suppliers (open purchase invoices).</summary>
    Payables,
}

/// <summary>
/// 7.6: open balances grouped by party and by how far past due they are, today. "Not due" is on or before the due date; the
/// others count whole days past it. Credit notes and payments are already inside each invoice's balance (INV-10).
/// </summary>
public sealed record AgeingQuery(AgeingKind Kind) : IQuery<Result<AgeingReport>>;

public sealed record AgeingReport(AgeingKind Kind, DateOnly AsOf, IReadOnlyList<AgeingRow> Rows, AgeingBuckets Totals);

public sealed record AgeingRow(Guid PartyId, string PartyName, int InvoiceCount, AgeingBuckets Buckets);

public sealed record AgeingBuckets(decimal NotDue, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90)
{
    public decimal Total => NotDue + Days1To30 + Days31To60 + Days61To90 + Over90;

    public static AgeingBuckets Of(IEnumerable<(int DaysPastDue, decimal Balance)> items)
    {
        decimal notDue = 0, d30 = 0, d60 = 0, d90 = 0, over = 0;
        foreach (var (days, balance) in items)
        {
            switch (days)
            {
                case <= 0: notDue += balance; break;
                case <= 30: d30 += balance; break;
                case <= 60: d60 += balance; break;
                case <= 90: d90 += balance; break;
                default: over += balance; break;
            }
        }

        return new AgeingBuckets(notDue, d30, d60, d90, over);
    }
}

/// <summary>7.6: the cash book of one account for a period, with the balance carried in and the running balance after each line.</summary>
public sealed record CashBookQuery(Guid FinancialAccountId, DateOnly From, DateOnly To) : IQuery<Result<CashBookReport>>;

public sealed record CashBookReport(
    Guid FinancialAccountId, string AccountName, DateOnly From, DateOnly To, decimal OpeningBalance, decimal TotalIn, decimal TotalOut, decimal ClosingBalance,
    IReadOnlyList<CashBookLine> Lines);

public sealed record CashBookLine(DateOnly Date, AccountSourceType SourceType, Guid SourceId, string? SourceNumber, decimal In, decimal Out, decimal Balance);

[RequiresPermission(Permissions.Reports.Finance)]
[RequiresModule(ModuleCodes.Reports)]
public sealed class AgeingHandler(IAppDbContext db, ITenantContext tenant, IClock clock) : IHandler<AgeingQuery, Result<AgeingReport>>
{
    public async Task<Result<AgeingReport>> HandleAsync(AgeingQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        List<(Guid PartyId, string Name, int Days, decimal Balance)> open;
        if (request.Kind == AgeingKind.Receivables)
        {
            var names = await db.Set<Customer>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
            var invoices = await db.Set<SalesInvoice>().AsNoTracking()
                .Where(i => i.Status == SalesInvoiceStatus.Issued || i.Status == SalesInvoiceStatus.PartiallyPaid)
                .Select(i => new { i.CustomerId, i.DueDate, i.Total, i.PaidAmount, i.CreditedAmount })
                .ToListAsync(cancellationToken);
            open = [.. invoices.Select(i => (i.CustomerId, names.GetValueOrDefault(i.CustomerId, string.Empty), today.DayNumber - i.DueDate.DayNumber, (i.Total - i.PaidAmount - i.CreditedAmount).Amount))];
        }
        else
        {
            var names = await db.Set<Supplier>().AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
            var invoices = await db.Set<PurchaseInvoice>().AsNoTracking()
                .Where(i => i.Status == PurchaseInvoiceStatus.Posted)
                .Select(i => new { i.SupplierId, i.DueDate, i.Total, i.PaidAmount, i.CreditedAmount })
                .ToListAsync(cancellationToken);
            open = [.. invoices.Select(i => (i.SupplierId, names.GetValueOrDefault(i.SupplierId, string.Empty), today.DayNumber - i.DueDate.DayNumber, (i.Total - i.PaidAmount - i.CreditedAmount).Amount))];
        }

        var rows = open
            .Where(o => o.Balance > 0)
            .GroupBy(o => (o.PartyId, o.Name))
            .Select(g => new AgeingRow(g.Key.PartyId, g.Key.Name, g.Count(), AgeingBuckets.Of(g.Select(o => (o.Days, o.Balance)))))
            .OrderByDescending(r => r.Buckets.Total)
            .ThenBy(r => r.PartyName)
            .ToList();
        var totals = AgeingBuckets.Of(open.Where(o => o.Balance > 0).Select(o => (o.Days, o.Balance)));
        return new AgeingReport(request.Kind, today, rows, totals);
    }
}

[RequiresPermission(Permissions.Reports.Finance)]
[RequiresModule(ModuleCodes.Reports)]
public sealed class CashBookHandler(IAppDbContext db) : IHandler<CashBookQuery, Result<CashBookReport>>
{
    public async Task<Result<CashBookReport>> HandleAsync(CashBookQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.To < request.From)
        {
            return Error.Validation("PAY-2", "Errors.Validation", new Dictionary<string, string[]> { ["To"] = ["Errors.Reports.PeriodInvalid"] });
        }

        var account = await db.Set<FinancialAccount>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == request.FinancialAccountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("PAY-2", "Errors.Accounts.NotFound");
        }

        var accountId = account.Id;
        var from = request.From;
        var to = request.To;
        var before = await db.Set<AccountTransaction>().AsNoTracking()
            .Where(t => t.FinancialAccountId == accountId && t.TransactionDate < from)
            .Select(t => new { t.Direction, t.Amount })
            .ToListAsync(cancellationToken);
        var opening = account.OpeningBalance + Money.Sum(before.Select(t => t.Direction > 0 ? t.Amount : Money.Zero - t.Amount));

        var rows = await db.Set<AccountTransaction>().AsNoTracking()
            .Where(t => t.FinancialAccountId == accountId && t.TransactionDate >= from && t.TransactionDate <= to)
            .OrderBy(t => t.TransactionDate).ThenBy(t => t.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var numbers = await SourceNumbersAsync(rows, cancellationToken);
        var balance = opening;
        var lines = new List<CashBookLine>();
        foreach (var row in rows)
        {
            balance = row.Direction > 0 ? balance + row.Amount : balance - row.Amount;
            lines.Add(new CashBookLine(
                row.TransactionDate, row.SourceType, row.SourceId, numbers.GetValueOrDefault(row.SourceId),
                row.Direction > 0 ? row.Amount.Amount : 0m, row.Direction < 0 ? row.Amount.Amount : 0m, balance.Amount));
        }

        return new CashBookReport(
            account.Id, account.Name, from, to, opening.Amount, lines.Sum(l => l.In), lines.Sum(l => l.Out), balance.Amount, lines);
    }

    private async Task<Dictionary<Guid, string>> SourceNumbersAsync(List<AccountTransaction> rows, CancellationToken cancellationToken)
    {
        var numbers = new Dictionary<Guid, string>();
        var payments = rows.Where(r => r.SourceType == AccountSourceType.Payment).Select(r => r.SourceId).Distinct().ToList();
        foreach (var p in await db.Set<Payment>().AsNoTracking().Where(p => payments.Contains(p.Id)).Select(p => new { p.Id, p.DisplayNumber }).ToListAsync(cancellationToken))
        {
            numbers[p.Id] = p.DisplayNumber;
        }

        var expenses = rows.Where(r => r.SourceType == AccountSourceType.Expense).Select(r => r.SourceId).Distinct().ToList();
        foreach (var e in await db.Set<Expense>().AsNoTracking().Where(e => expenses.Contains(e.Id)).Select(e => new { e.Id, e.DisplayNumber }).ToListAsync(cancellationToken))
        {
            numbers[e.Id] = e.DisplayNumber ?? string.Empty;
        }

        var income = rows.Where(r => r.SourceType == AccountSourceType.Income).Select(r => r.SourceId).Distinct().ToList();
        foreach (var i in await db.Set<Income>().AsNoTracking().Where(i => income.Contains(i.Id)).Select(i => new { i.Id, i.DisplayNumber }).ToListAsync(cancellationToken))
        {
            numbers[i.Id] = i.DisplayNumber ?? string.Empty;
        }

        return numbers;
    }
}
