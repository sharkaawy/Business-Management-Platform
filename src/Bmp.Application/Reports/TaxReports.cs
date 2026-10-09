using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Reports;

/// <summary>
/// TAX-10: output tax (sales, and income that is not a sale) and input tax (purchases and expenses) for a period, per rate and per branch, with
/// the exempt and zero-rated totals, the credit-note and purchase-return adjustments, and the net payable. Only issued or posted, non-cancelled,
/// non-voided documents count; the period is by document date. <see cref="BranchId"/> narrows it to one branch.
/// </summary>
public sealed record TaxReportQuery(DateOnly From, DateOnly To, Guid? BranchId = null) : IQuery<Result<TaxReport>>;

/// <summary>One line of the report: a tax kind and rate with the net amount and the tax on it.</summary>
public sealed record TaxRateRow(TaxType TaxType, decimal Rate, int Lines, decimal Net, decimal Tax);

/// <summary>Everything on one side (output or input): the rows, and the totals the tax return asks for.</summary>
public sealed record TaxSide(IReadOnlyList<TaxRateRow> Rows, decimal TaxableNet, decimal ZeroRatedNet, decimal ExemptNet, decimal Tax);

/// <summary>Credit notes (against output tax) or purchase returns (against input tax) in the period.</summary>
public sealed record TaxAdjustment(int Documents, decimal Net, decimal Tax);

public sealed record TaxBranchRow(Guid BranchId, string BranchName, decimal OutputTax, decimal OutputAdjustment, decimal InputTax, decimal InputAdjustment, decimal NetPayable);

public sealed record TaxReport(
    DateOnly From, DateOnly To, Guid? BranchId, TaxSide Output, TaxAdjustment CreditNotes, TaxSide Input, TaxAdjustment PurchaseReturns,
    decimal NetOutputTax, decimal NetInputTax, decimal NetPayable, IReadOnlyList<TaxBranchRow> Branches);

[RequiresPermission(Permissions.Reports.Tax)]
[RequiresModule(ModuleCodes.Reports)]
public sealed class TaxReportHandler(IAppDbContext db) : IHandler<TaxReportQuery, Result<TaxReport>>
{
    private sealed record Line(Guid BranchId, TaxType TaxType, decimal Rate, decimal Net, decimal Tax);

    private sealed record Adjustment(Guid BranchId, decimal Net, decimal Tax);

    public async Task<Result<TaxReport>> HandleAsync(TaxReportQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.To < request.From)
        {
            return Error.Validation("TAX-10", "Errors.Validation", new Dictionary<string, string[]> { ["To"] = ["Errors.Reports.PeriodInvalid"] });
        }

        var start = request.From;
        var end = request.To;
        var branch = request.BranchId;
        var live = new[] { SalesInvoiceStatus.Issued, SalesInvoiceStatus.PartiallyPaid, SalesInvoiceStatus.Paid };

        // Each source is one narrow query (R20): the lines of the documents in the period, projected to the five numbers the report needs.
        var salesLines = await (
            from item in db.Set<SalesInvoiceItem>().AsNoTracking()
            join invoice in db.Set<SalesInvoice>().AsNoTracking() on item.SalesInvoiceId equals invoice.Id
            where live.Contains(invoice.Status) && invoice.InvoiceDate >= start && invoice.InvoiceDate <= end && (branch == null || invoice.BranchId == branch) && item.TaxType != null
            select new { invoice.BranchId, item.TaxType, item.TaxRate, item.NetAmount, item.TaxAmount })
            .ToListAsync(cancellationToken);
        var income = await db.Set<Income>().AsNoTracking()
            .Where(i => i.Status == CashDocumentStatus.Posted && i.DocumentDate >= start && i.DocumentDate <= end && (branch == null || i.BranchId == branch) && i.TaxType != null)
            .Select(i => new { i.BranchId, i.TaxType, i.TaxRate, i.NetAmount, i.TaxAmount })
            .ToListAsync(cancellationToken);
        var purchaseLines = await (
            from item in db.Set<PurchaseInvoiceItem>().AsNoTracking()
            join invoice in db.Set<PurchaseInvoice>().AsNoTracking() on item.PurchaseInvoiceId equals invoice.Id
            where invoice.Status == PurchaseInvoiceStatus.Posted && invoice.InvoiceDate >= start && invoice.InvoiceDate <= end && (branch == null || invoice.BranchId == branch) && item.TaxType != null
            select new { invoice.BranchId, item.TaxType, item.TaxRate, item.NetAmount, item.TaxAmount })
            .ToListAsync(cancellationToken);
        var expenses = await db.Set<Expense>().AsNoTracking()
            .Where(e => e.Status == CashDocumentStatus.Posted && e.DocumentDate >= start && e.DocumentDate <= end && (branch == null || e.BranchId == branch) && e.TaxType != null)
            .Select(e => new { e.BranchId, e.TaxType, e.TaxRate, e.NetAmount, e.TaxAmount })
            .ToListAsync(cancellationToken);
        var creditNotes = await db.Set<CreditNote>().AsNoTracking()
            .Where(n => n.IssueDate >= start && n.IssueDate <= end && (branch == null || n.BranchId == branch))
            .Select(n => new { n.BranchId, n.Subtotal, n.TaxTotal })
            .ToListAsync(cancellationToken);
        var returns = await db.Set<PurchaseReturn>().AsNoTracking()
            .Where(r => r.Status == PurchaseReturnStatus.Posted && r.ReturnDate >= start && r.ReturnDate <= end && (branch == null || r.BranchId == branch))
            .Select(r => new { r.BranchId, r.Subtotal, r.TaxTotal })
            .ToListAsync(cancellationToken);
        var names = await db.Set<Branch>().AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);

        List<Line> output = [.. salesLines.Select(l => new Line(l.BranchId, l.TaxType!.Value, l.TaxRate ?? 0m, l.NetAmount.Amount, l.TaxAmount.Amount)),
            .. income.Select(l => new Line(l.BranchId, l.TaxType!.Value, l.TaxRate ?? 0m, l.NetAmount.Amount, l.TaxAmount.Amount))];
        List<Line> input = (
            [.. purchaseLines.Select(l => new Line(l.BranchId, l.TaxType!.Value, l.TaxRate ?? 0m, l.NetAmount.Amount, l.TaxAmount.Amount)),
            .. expenses.Select(l => new Line(l.BranchId, l.TaxType!.Value, l.TaxRate ?? 0m, l.NetAmount.Amount, l.TaxAmount.Amount))]);
        var credit = creditNotes.Select(n => new Adjustment(n.BranchId, n.Subtotal.Amount, n.TaxTotal.Amount)).ToList();
        var back = returns.Select(r => new Adjustment(r.BranchId, r.Subtotal.Amount, r.TaxTotal.Amount)).ToList();

        var outputSide = Side(output);
        var inputSide = Side(input);
        var creditTotal = Adjust(credit);
        var backTotal = Adjust(back);
        var netOutput = outputSide.Tax - creditTotal.Tax;
        var netInput = inputSide.Tax - backTotal.Tax;

        var branchIds = output.Select(l => l.BranchId).Concat(input.Select(l => l.BranchId)).Concat(credit.Select(a => a.BranchId)).Concat(back.Select(a => a.BranchId)).Distinct();
        var branches = branchIds
            .Select(id =>
            {
                var outTax = output.Where(l => l.BranchId == id).Sum(l => l.Tax);
                var outAdj = credit.Where(a => a.BranchId == id).Sum(a => a.Tax);
                var inTax = input.Where(l => l.BranchId == id).Sum(l => l.Tax);
                var inAdj = back.Where(a => a.BranchId == id).Sum(a => a.Tax);
                return new TaxBranchRow(id, names.GetValueOrDefault(id, string.Empty), outTax, outAdj, inTax, inAdj, outTax - outAdj - (inTax - inAdj));
            })
            .OrderBy(b => b.BranchName)
            .ToList();

        return new TaxReport(start, end, branch, outputSide, creditTotal, inputSide, backTotal, netOutput, netInput, netOutput - netInput, branches);
    }

    private static TaxSide Side(IEnumerable<Line> lines)
    {
        var list = lines.ToList();
        var rows = list
            .GroupBy(l => (l.TaxType, l.Rate))
            .OrderBy(g => g.Key.TaxType)
            .ThenByDescending(g => g.Key.Rate)
            .Select(g => new TaxRateRow(g.Key.TaxType, g.Key.Rate, g.Count(), g.Sum(l => l.Net), g.Sum(l => l.Tax)))
            .ToList();
        return new TaxSide(
            rows,
            rows.Where(r => r.TaxType == TaxType.Standard).Sum(r => r.Net),
            rows.Where(r => r.TaxType == TaxType.ZeroRated).Sum(r => r.Net),
            rows.Where(r => r.TaxType == TaxType.Exempt).Sum(r => r.Net),
            rows.Sum(r => r.Tax));
    }

    private static TaxAdjustment Adjust(List<Adjustment> items) => new(items.Count, items.Sum(a => a.Net), items.Sum(a => a.Tax));
}
