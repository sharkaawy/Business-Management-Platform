using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Application.Reports;

/// <summary>A report flattened into plain tables: headers and rows of text, numbers and dates. This is all a file writer needs to know.</summary>
public sealed record ReportTable(string Title, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Writes tables to an Excel workbook. The library behind it lives in Infrastructure.</summary>
public interface IReportExporter
{
    byte[] ToExcel(string workbookTitle, IReadOnlyList<ReportTable> tables);
}

public enum ExportedReport
{
    Ageing,
    CashBook,
    Tax,
}

/// <summary>
/// Exports a report to Excel (plan 9). It needs <c>Reports.Export</c> and also the permission of the report itself: the report handlers are called
/// through their own pipeline, so exporting is never a way around who may read a report. PDF is the browser's Print on the report page (CN-005 item 5).
/// </summary>
public sealed record ExportReportQuery(
    ExportedReport Report, DateOnly? From = null, DateOnly? To = null, Guid? BranchId = null, Guid? AccountId = null, AgeingKind AgeingKind = AgeingKind.Receivables)
    : IQuery<Result<ReportFile>>;

public sealed record ReportFile(string FileName, string ContentType, byte[] Content);

[RequiresPermission(Permissions.Reports.Export)]
[RequiresModule(ModuleCodes.Reports)]
public sealed class ExportReportHandler(
    IHandler<TaxReportQuery, Result<TaxReport>> tax,
    IHandler<AgeingQuery, Result<AgeingReport>> ageing,
    IHandler<CashBookQuery, Result<CashBookReport>> cashBook,
    IReportExporter exporter,
    IClock clock,
    IAuditWriter audit) : IHandler<ExportReportQuery, Result<ReportFile>>
{
    private const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public async Task<Result<ReportFile>> HandleAsync(ExportReportQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stamp = clock.UtcNow.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
        string name;
        IReadOnlyList<ReportTable> tables;
        switch (request.Report)
        {
            case ExportedReport.Tax:
            {
                var result = await tax.HandleAsync(new TaxReportQuery(request.From ?? default, request.To ?? default, request.BranchId), cancellationToken);
                if (result.IsFailure)
                {
                    return result.Error;
                }

                (name, tables) = ($"tax-report-{result.Value.From:yyyyMMdd}-{result.Value.To:yyyyMMdd}", ReportTables.From(result.Value));
                break;
            }

            case ExportedReport.Ageing:
            {
                var result = await ageing.HandleAsync(new AgeingQuery(request.AgeingKind), cancellationToken);
                if (result.IsFailure)
                {
                    return result.Error;
                }

                (name, tables) = ($"{request.AgeingKind.ToString().ToLowerInvariant()}-ageing-{stamp}", ReportTables.From(result.Value));
                break;
            }

            case ExportedReport.CashBook:
            {
                var result = await cashBook.HandleAsync(new CashBookQuery(request.AccountId ?? Guid.Empty, request.From ?? default, request.To ?? default), cancellationToken);
                if (result.IsFailure)
                {
                    return result.Error;
                }

                (name, tables) = ($"cash-book-{result.Value.From:yyyyMMdd}-{result.Value.To:yyyyMMdd}", ReportTables.From(result.Value));
                break;
            }

            default:
                return Error.Validation("RPT-1", "Errors.Validation", new Dictionary<string, string[]> { ["Report"] = ["Errors.Reports.Unknown"] });
        }

        audit.Record("Report.Exported", nameof(ExportedReport), request.Report.ToString(), newValues: new { request.From, request.To, request.BranchId, request.AccountId });
        return new ReportFile(name + ".xlsx", ExcelType, exporter.ToExcel(name, tables));
    }
}

/// <summary>Turns each report into tables. Pure functions, so what lands in the workbook is tested without a file.</summary>
public static class ReportTables
{
    public static IReadOnlyList<ReportTable> From(TaxReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        static List<IReadOnlyList<object?>> Rate(TaxSide side) =>
            [.. side.Rows.Select(r => (IReadOnlyList<object?>)[r.TaxType.ToString(), r.TaxType == Bmp.Domain.Platform.TaxType.Standard ? r.Rate : null, r.Lines, r.Net, r.Tax])];

        string[] rateHeaders = ["Kind", "Rate %", "Lines", "Net amount", "Tax"];
        return
        [
            new ReportTable("Summary", ["Item", "Amount"],
            [
                ["From", report.From], ["To", report.To],
                ["Output tax (sales and income)", report.Output.Tax],
                ["Less credit notes", report.CreditNotes.Tax],
                ["Net output tax", report.NetOutputTax],
                ["Input tax (purchases and expenses)", report.Input.Tax],
                ["Less purchase returns", report.PurchaseReturns.Tax],
                ["Net input tax", report.NetInputTax],
                ["Net payable", report.NetPayable],
                ["Taxable sales (standard rate)", report.Output.TaxableNet],
                ["Zero-rated sales", report.Output.ZeroRatedNet],
                ["Exempt sales", report.Output.ExemptNet],
            ]),
            new ReportTable("Output by rate", rateHeaders, Rate(report.Output)),
            new ReportTable("Input by rate", rateHeaders, Rate(report.Input)),
            new ReportTable("Adjustments", ["Adjustment", "Documents", "Net amount", "Tax"],
            [
                ["Credit notes", report.CreditNotes.Documents, report.CreditNotes.Net, report.CreditNotes.Tax],
                ["Purchase returns", report.PurchaseReturns.Documents, report.PurchaseReturns.Net, report.PurchaseReturns.Tax],
            ]),
            new ReportTable("By branch", ["Branch", "Output tax", "Credit notes", "Input tax", "Purchase returns", "Net payable"],
                [.. report.Branches.Select(b => (IReadOnlyList<object?>)[b.BranchName, b.OutputTax, b.OutputAdjustment, b.InputTax, b.InputAdjustment, b.NetPayable])]),
        ];
    }

    public static IReadOnlyList<ReportTable> From(AgeingReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var party = report.Kind == AgeingKind.Payables ? "Supplier" : "Customer";
        var rows = report.Rows
            .Select(r => (IReadOnlyList<object?>)[r.PartyName, r.InvoiceCount, r.Buckets.NotDue, r.Buckets.Days1To30, r.Buckets.Days31To60, r.Buckets.Days61To90, r.Buckets.Over90, r.Buckets.Total])
            .ToList();
        rows.Add(["Total", null, report.Totals.NotDue, report.Totals.Days1To30, report.Totals.Days31To60, report.Totals.Days61To90, report.Totals.Over90, report.Totals.Total]);
        return [new ReportTable($"Ageing as of {report.AsOf:yyyy-MM-dd}", [party, "Invoices", "Not due", "1-30", "31-60", "61-90", "Over 90", "Total"], rows)];
    }

    public static IReadOnlyList<ReportTable> From(CashBookReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var rows = new List<IReadOnlyList<object?>>();
        rows.Add(["Balance brought forward", null, null, null, null, report.OpeningBalance]);
        rows.AddRange(report.Lines.Select(l => (IReadOnlyList<object?>)[l.Date, l.SourceType.ToString(), l.SourceNumber, l.In == 0 ? null : l.In, l.Out == 0 ? null : l.Out, l.Balance]));
        rows.Add(["Total and closing balance", null, null, report.TotalIn, report.TotalOut, report.ClosingBalance]);
        return [new ReportTable(report.AccountName, ["Date", "Source", "Number", "In", "Out", "Balance"], rows)];
    }
}
