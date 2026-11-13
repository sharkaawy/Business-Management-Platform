using System.Globalization;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Sales;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Sales.Invoices;

/// <summary>
/// A print view of an issued invoice in Arabic or English (RTL for Arabic), with Western or Arabic-Indic digits. It is plain HTML
/// laid out for paper: Print (or "Save as PDF") in the browser makes the PDF.
/// </summary>
public sealed class PrintModel(
    IPermissionService permissions,
    IHandler<GetSalesInvoiceQuery, Result<SalesInvoiceView>> get) : BmpPageModel(permissions)
{
    private static readonly Dictionary<string, (string Ar, string En)> Words = new()
    {
        ["title"] = ("فاتورة ضريبية", "Tax invoice"),
        ["cancelled"] = ("ملغاة", "Cancelled"),
        ["number"] = ("رقم الفاتورة", "Invoice no."),
        ["date"] = ("التاريخ", "Date"),
        ["due"] = ("الاستحقاق", "Due"),
        ["seller"] = ("البائع", "Seller"),
        ["buyer"] = ("العميل", "Customer"),
        ["taxno"] = ("الرقم الضريبي", "Tax no."),
        ["item"] = ("البند", "Item"),
        ["qty"] = ("الكمية", "Qty"),
        ["price"] = ("السعر", "Unit price"),
        ["discount"] = ("الخصم", "Discount"),
        ["net"] = ("الصافي", "Net"),
        ["tax"] = ("الضريبة", "Tax"),
        ["total"] = ("الإجمالي", "Total"),
        ["subtotal"] = ("المجموع قبل الخصم", "Subtotal"),
        ["taxable"] = ("الخاضع للضريبة", "Taxable"),
        ["zero"] = ("بنسبة صفر", "Zero-rated"),
        ["exempt"] = ("المعفى", "Exempt"),
        ["exemptreason"] = ("سبب الإعفاء", "Exemption reason"),
        ["taxtotal"] = ("إجمالي الضريبة", "Total tax"),
        ["paid"] = ("المدفوع", "Paid"),
        ["credited"] = ("إشعارات الدائن", "Credited"),
        ["balance"] = ("المتبقي", "Balance"),
        ["notes"] = ("ملاحظات", "Notes"),
        ["incl"] = ("الأسعار شاملة الضريبة", "Prices include tax"),
        ["excl"] = ("الأسعار غير شاملة الضريبة", "Prices exclude tax"),
        ["print"] = ("طباعة / حفظ PDF", "Print / Save as PDF"),
        ["Standard"] = ("قياسية", "Standard"),
        ["ZeroRated"] = ("صفرية", "Zero-rated"),
        ["Exempt"] = ("معفاة", "Exempt"),
    };

    public SalesInvoiceView? Invoice { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>"ar" or "en". Anything else is English.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Lang { get; set; }

    /// <summary>"ar" for Arabic-Indic digits (٠١٢…), otherwise Western digits.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Digits { get; set; }

    public bool IsArabic => string.Equals(Lang, "ar", StringComparison.OrdinalIgnoreCase);

    public string Dir => IsArabic ? "rtl" : "ltr";

    public string T(string key) => Words.TryGetValue(key, out var w) ? (IsArabic ? w.Ar : w.En) : key;

    public string Number(decimal value, string format = "0.000") => Digitize(value.ToString(format, CultureInfo.InvariantCulture));

    public string Date(DateOnly date) => Digitize(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public string Digitize(string text) =>
        string.Equals(Digits, "ar", StringComparison.OrdinalIgnoreCase)
            ? string.Create(text.Length, text, (span, source) =>
            {
                for (var i = 0; i < source.Length; i++)
                {
                    span[i] = source[i] is >= '0' and <= '9' ? (char)('٠' + (source[i] - '0')) : source[i] == '.' ? '٫' : source[i];
                }
            })
            : text;

    public string TaxLabel(InvoiceTax line) => line.Rate is null ? T(line.Type) : $"{T(line.Type)} {Number(line.Rate.Value, "0.####")}%";

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetSalesInvoiceQuery(Id), Ct);
        Invoice = result.IsSuccess ? result.Value : null;
        return Invoice is null || Invoice.Status == SalesInvoiceStatus.Draft ? NotFound() : Page();
    }
}

public sealed record InvoiceTax(string Type, decimal? Rate);
