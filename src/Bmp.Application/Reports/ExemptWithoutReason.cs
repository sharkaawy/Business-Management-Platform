using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Reports;

/// <summary>
/// TAX-3 (CN-013): the exempt sales-invoice lines that were issued before an exemption reason was required, so the accountant can review them.
/// Nothing on those invoices is changed (INV-4); the list is only the work list for a decision. Branch scope applies through the invoices.
/// </summary>
public sealed record ExemptWithoutReasonQuery(DateOnly? From = null, DateOnly? To = null) : IQuery<Result<IReadOnlyList<ExemptWithoutReasonRow>>>;

public sealed record ExemptWithoutReasonRow(
    Guid InvoiceId, string? DisplayNumber, DateOnly InvoiceDate, SalesInvoiceStatus Status, string? CustomerName, int LineNo, string Description, decimal NetAmount);

[RequiresPermission(Permissions.Reports.Tax)]
[RequiresModule(ModuleCodes.Reports)]
public sealed class ExemptWithoutReasonHandler(IAppDbContext db) : IHandler<ExemptWithoutReasonQuery, Result<IReadOnlyList<ExemptWithoutReasonRow>>>
{
    public async Task<Result<IReadOnlyList<ExemptWithoutReasonRow>>> HandleAsync(ExemptWithoutReasonQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.From is { } from && request.To is { } to && to < from)
        {
            return Error.Validation("TAX-3", "Errors.Validation", new Dictionary<string, string[]> { ["To"] = ["Errors.Reports.PeriodInvalid"] });
        }

        var start = request.From ?? DateOnly.MinValue;
        var end = request.To ?? DateOnly.MaxValue;
        var rows = await (
            from item in db.Set<SalesInvoiceItem>().AsNoTracking()
            join invoice in db.Set<SalesInvoice>().AsNoTracking() on item.SalesInvoiceId equals invoice.Id
            where invoice.Status != SalesInvoiceStatus.Draft && invoice.InvoiceDate >= start && invoice.InvoiceDate <= end
                && item.TaxType == TaxType.Exempt && item.TaxExemptionReasonId == null
            orderby invoice.InvoiceDate, invoice.Number, item.LineNo
            select new ExemptWithoutReasonRow(invoice.Id, invoice.DisplayNumber, invoice.InvoiceDate, invoice.Status, invoice.CustomerName, item.LineNo, item.Description, item.NetAmount.Amount))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<ExemptWithoutReasonRow>>(rows);
    }
}
