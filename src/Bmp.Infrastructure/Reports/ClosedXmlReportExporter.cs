using Bmp.Application.Reports;
using ClosedXML.Excel;

namespace Bmp.Infrastructure.Reports;

/// <summary>Writes report tables to an .xlsx workbook with ClosedXML: one sheet per table, bold headers, numbers kept as numbers, dates as dates.</summary>
internal sealed class ClosedXmlReportExporter : IReportExporter
{
    private const string AmountFormat = "#,##0.000";
    private const string DateFormat = "yyyy-mm-dd";

    public byte[] ToExcel(string workbookTitle, IReadOnlyList<ReportTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        using var workbook = new XLWorkbook();
        workbook.Properties.Title = workbookTitle;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var table in tables)
        {
            var sheet = workbook.AddWorksheet(SheetName(table.Title, used));
            for (var c = 0; c < table.Headers.Count; c++)
            {
                var header = sheet.Cell(1, c + 1);
                header.Value = table.Headers[c];
                header.Style.Font.Bold = true;
                header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9ECEF");
            }

            for (var r = 0; r < table.Rows.Count; r++)
            {
                var row = table.Rows[r];
                for (var c = 0; c < row.Count; c++)
                {
                    Write(sheet.Cell(r + 2, c + 1), row[c]);
                }
            }

            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents();
        }

        if (!workbook.Worksheets.Any())
        {
            workbook.AddWorksheet("Report");
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void Write(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                break;
            case decimal d:
                cell.Value = d;
                cell.Style.NumberFormat.Format = AmountFormat;
                break;
            case int i:
                cell.Value = i;
                break;
            case DateOnly date:
                cell.Value = date.ToDateTime(TimeOnly.MinValue);
                cell.Style.NumberFormat.Format = DateFormat;
                break;
            default:
                cell.Value = Safe(value.ToString() ?? string.Empty);
                break;
        }
    }

    /// <summary>
    /// A cell that starts with = + - or @ would be read as a formula by Excel. Names and descriptions come from users, so such text is stored as
    /// text with a leading apostrophe-free guard: a single space is added in front.
    /// </summary>
    private static string Safe(string text) => text.Length > 0 && "=+-@".Contains(text[0]) ? " " + text : text;

    private static string SheetName(string title, HashSet<string> used)
    {
        var clean = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim();
        clean = clean.Length == 0 ? "Sheet" : clean.Length > 31 ? clean[..31] : clean;
        var name = clean;
        for (var n = 2; !used.Add(name); n++)
        {
            var suffix = $" ({n})";
            name = clean[..Math.Min(clean.Length, 31 - suffix.Length)] + suffix;
        }

        return name;
    }
}
