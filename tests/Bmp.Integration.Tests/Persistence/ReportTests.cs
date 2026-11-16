using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Purchasing;
using Bmp.Application.Reports;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>Phase 9: the tax report (TAX-10), the dashboard figures, Excel export, and the query budget of every report (R20).</summary>
public sealed class ReportTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Day = new(2026, 10, 7);
    private static readonly DateOnly From = new(2026, 10, 1);
    private static readonly DateOnly To = new(2026, 10, 31);

    // "Today" is pinned: documents dated today, the month on the dashboard and the cash book period all follow the host's clock, and the
    // Activity's own time zone (a day ahead of UTC in the evening) used to move them apart whenever the suite ran after 20:00 UTC.
    // November, so that the October scenarios stay outside "this month".
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    private readonly HostHarness _host = new(fixture.ConnectionString, services => services.AddSingleton<IClock>(new FakeClock { UtcNow = Now }));

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task The_tax_report_adds_output_and_input_tax_per_rate_with_exempt_zero_rated_and_the_adjustments()
    {
        var s = await Setup();
        var standard = await Invoice(s, s.Vat, 10m, Day); // 150.000 + 7.500
        await Invoice(s, s.Zero, 2m, Day); // 30.000
        await Invoice(s, s.Exempt, 1m, Day); // 15.000
        await Return(s, standard, 4m); // credit note 60.000 + 3.000
        await Cancelled(s); // never counts
        await Draft(s); // never counts
        await Income(s, 200m); // output tax 10.000
        await Expense(s, 100m); // input tax 5.000
        await PurchaseReturn(s, 10m); // 100.000 + 5.000 off the input tax

        var report = (await Tax(s, From, To)).Value;

        var standardRow = report.Output.Rows.Single(r => r.TaxType == TaxType.Standard);
        (standardRow.Rate, standardRow.Lines, standardRow.Net, standardRow.Tax).ShouldBe((5m, 2, 350m, 17.5m)); // the invoice line and the income
        (report.Output.TaxableNet, report.Output.ZeroRatedNet, report.Output.ExemptNet, report.Output.Tax).ShouldBe((350m, 30m, 15m, 17.5m));
        (report.CreditNotes.Documents, report.CreditNotes.Net, report.CreditNotes.Tax).ShouldBe((1, 60m, 3m));
        (report.Input.TaxableNet, report.Input.Tax).ShouldBe((10100m, 505m)); // the purchase invoice and the expense
        (report.PurchaseReturns.Documents, report.PurchaseReturns.Net, report.PurchaseReturns.Tax).ShouldBe((1, 100m, 5m));
        (report.NetOutputTax, report.NetInputTax, report.NetPayable).ShouldBe((14.5m, 500m, -485.5m));

        var branch = report.Branches.Single();
        (branch.BranchName.Length > 0, branch.OutputTax, branch.OutputAdjustment, branch.InputTax, branch.InputAdjustment, branch.NetPayable).ShouldBe((true, 17.5m, 3m, 505m, 5m, -485.5m));
    }

    [Fact]
    public async Task The_period_the_branch_and_the_dates_narrow_the_report()
    {
        var s = await Setup();
        await Invoice(s, s.Vat, 2m, Day);
        await Invoice(s, s.Vat, 2m, new DateOnly(2026, 11, 3));

        (await Tax(s, From, To)).Value.Output.Tax.ShouldBe(1.5m);
        (await Tax(s, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30))).Value.Output.Tax.ShouldBe(1.5m);
        (await Tax(s, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31))).Value.Output.Rows.ShouldBeEmpty();
        (await Tax(s, From, To, Guid.NewGuid())).Value.Branches.ShouldBeEmpty(); // another branch
        (await Tax(s, To, From)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Tax(s, Day, Day)).Value.Output.Tax.ShouldBe(1.5m); // both ends are included
    }

    [Fact]
    public async Task A_voided_expense_and_a_voided_income_leave_the_tax_report()
    {
        var s = await Setup();
        var expense = await Expense(s, 100m);
        var income = await Income(s, 100m);
        (await Tax(s, From, To)).Value.NetPayable.ShouldBe(5m - 505m); // output 5 (income), input 500 + 5 (purchase, expense)

        (await _host.Run<VoidExpenseCommand, Result>(s.Owner, new VoidExpenseCommand(expense, "Mistake"), s.Activity)).IsSuccess.ShouldBeTrue();
        (await _host.Run<VoidIncomeCommand, Result>(s.Owner, new VoidIncomeCommand(income, "Mistake"), s.Activity)).IsSuccess.ShouldBeTrue();

        var report = (await Tax(s, From, To)).Value;
        (report.Output.Tax, report.Input.Tax).ShouldBe((0m, 500m)); // only the purchase invoice is left
    }

    [Fact]
    public async Task Only_roles_with_the_tax_permission_read_the_tax_report_and_other_Activities_see_nothing()
    {
        var s = await Setup();
        var other = await Setup();
        await Invoice(s, s.Vat, 2m, Day);

        (await _host.Run<TaxReportQuery, Result<TaxReport>>(s.Cashier, new TaxReportQuery(From, To), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<TaxReportQuery, Result<TaxReport>>(other.Owner, new TaxReportQuery(From, To), other.Activity)).Value.Output.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_dashboard_shows_the_months_sales_what_is_owed_the_cash_and_the_top_customers()
    {
        var s = await Setup();
        var first = await Invoice(s, s.Vat, 10m, Today); // 157.500
        await Invoice(s, s.Vat, 2m, Today); // 31.500
        await Receive(s, 57.5m, first);
        await Expense(s, 100m); // 105.000, dated 7 October: counts only in October

        var snapshot = (await _host.Run<FinanceSnapshotQuery, Result<FinanceSnapshot>>(s.Owner, new FinanceSnapshotQuery(), s.Activity)).Value;

        (snapshot.MonthInvoices, snapshot.MonthSales, snapshot.MonthSalesTax).ShouldBe((2, 189m, 9m));
        (snapshot.Receivables, snapshot.OverdueInvoices).ShouldBe((131.5m, 0)); // 189 less 57.5 paid; due today is not overdue
        snapshot.Payables.ShouldBe(10500m);
        (snapshot.CashBalance, snapshot.BankBalance).ShouldBe((57.5m - 105m, 0m));
        var top = snapshot.TopCustomers.Single();
        (top.Name, top.Invoices, top.Total).ShouldBe(("Zed", 2, 189m));
    }

    [Fact]
    public async Task An_export_is_a_real_workbook_that_needs_the_export_and_the_report_permission()
    {
        var s = await Setup();
        await Invoice(s, s.Vat, 10m, Day);

        var file = (await _host.Run<ExportReportQuery, Result<ReportFile>>(s.Owner, new ExportReportQuery(ExportedReport.Tax, From, To), s.Activity)).Value;

        file.FileName.ShouldBe("tax-report-20261001-20261031.xlsx");
        file.ContentType.ShouldContain("spreadsheetml");
        file.Content.Take(2).ShouldBe(new byte[] { 0x50, 0x4B }); // an .xlsx is a zip file
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(file.Content));
        workbook.Worksheets.Select(w => w.Name).ShouldBe(["Summary", "Output by rate", "Input by rate", "Adjustments", "By branch"]);
        workbook.Worksheet("Output by rate").Cell(2, 5).GetDouble().ShouldBe(7.5);

        (await _host.Run<ExportReportQuery, Result<ReportFile>>(s.Cashier, new ExportReportQuery(ExportedReport.Tax, From, To), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<ExportReportQuery, Result<ReportFile>>(s.Owner, new ExportReportQuery(ExportedReport.Tax, To, From), s.Activity)).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public void Report_tables_keep_numbers_dates_and_text_apart_and_the_workbook_guards_formulas()
    {
        var exporter = new Bmp.Infrastructure.Reports.ClosedXmlReportExporter();
        var table = new ReportTable(
            "A very long sheet title that goes past thirty one characters [x]", ["Name", "Amount", "Day", "Count"],
            [["=SUM(A1:A9)", 12.345m, new DateOnly(2026, 10, 7), 3], ["plain", null, null, null]]);

        var bytes = exporter.ToExcel("test", [table, table]);

        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        var names = workbook.Worksheets.Select(w => w.Name).ToList();
        names.Count.ShouldBe(2);
        names.ShouldAllBe(n => n.Length <= 31);
        names.Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(2);
        var sheet = workbook.Worksheet(1);
        sheet.Cell(2, 1).HasFormula.ShouldBeFalse(); // text that looks like a formula stays text
        sheet.Cell(2, 2).GetDouble().ShouldBe(12.345);
        sheet.Cell(2, 3).GetDateTime().ShouldBe(new DateTime(2026, 10, 7));
        sheet.Cell(2, 4).GetDouble().ShouldBe(3);
    }

    [Fact]
    public async Task The_cash_book_and_the_ageing_export_to_excel_too()
    {
        var s = await Setup();
        var invoice = await Invoice(s, s.Vat, 2m, Day);
        await Receive(s, 10m, invoice);

        // The receipt is dated on the host's clock (mid-November), so the period has to reach it and not stop at the end of the scenario month.
        var book = (await _host.Run<ExportReportQuery, Result<ReportFile>>(s.Owner, new ExportReportQuery(ExportedReport.CashBook, From, Today, AccountId: s.Cash), s.Activity)).Value;
        var ageing = (await _host.Run<ExportReportQuery, Result<ReportFile>>(s.Owner, new ExportReportQuery(ExportedReport.Ageing, AgeingKind: AgeingKind.Receivables), s.Activity)).Value;

        book.FileName.ShouldStartWith("cash-book-");
        ageing.FileName.ShouldStartWith("receivables-ageing-");
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(book.Content));
        workbook.Worksheets.Single().Cell(3, 6).GetDouble().ShouldBe(10); // running balance after the receipt
    }

    // ---- R20: the number of SQL commands does not depend on the number of documents -------------------------------------

    [Fact]
    public async Task Every_report_runs_a_fixed_number_of_queries_however_many_documents_there_are()
    {
        var s = await Setup();
        var few = await Counts(s);

        for (var n = 0; n < 6; n++)
        {
            var invoice = await Invoice(s, s.Vat, 1m, Today);
            await Receive(s, 1m, invoice);
        }

        var many = await Counts(s);

        many.ShouldBe(few);
        few.Values.ShouldAllBe(c => c <= 12, string.Join(", ", few.Select(p => $"{p.Key}={p.Value}")));
    }

    [Fact]
    public async Task Every_list_runs_a_fixed_number_of_queries_however_many_rows_there_are()
    {
        // R20, plan 12: an N+1 shows up here as a count that grows with the rows. Every List*Handler that can be built
        // from the database context, the tenant and the clock is run against a few rows and against many.
        var s = await Setup();
        var invoice = await Invoice(s, s.Vat, 1m, Today);
        await Receive(s, 1m, invoice);
        var few = await ListCounts(s);

        for (var n = 0; n < 6; n++)
        {
            var more = await Invoice(s, s.Vat, 1m, Today);
            await Receive(s, 1m, more);
            await _host.Run<CreateCustomerCommand, Result<Guid>>(
                s.Owner, new CreateCustomerCommand(new PartyInput($"EXTRA{n}", $"Extra {n}", null, null, null, null, null, null, null, null), CustomerType.Individual, null), s.Activity);
        }

        var many = await ListCounts(s);

        few.Count.ShouldBeGreaterThanOrEqualTo(20, "most list handlers should have been measured: " + string.Join(", ", few.Keys));
        many.ShouldBe(few);
        few.Where(p => p.Value > 8).Select(p => $"{p.Key}={p.Value}").ShouldBeEmpty();
    }

    private async Task<SortedDictionary<string, int>> ListCounts(Scene s)
    {
        var counts = new SortedDictionary<string, int>();
        var handlers = typeof(Bmp.Application.DependencyInjection).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && t.Name.StartsWith("List", StringComparison.Ordinal) && t.Name.EndsWith("Handler", StringComparison.Ordinal))
            .OrderBy(t => t.Name, StringComparer.Ordinal);

        foreach (var handler in handlers)
        {
            var counter = new QueryCounter();
            var tenant = new TenantContext();
            using var scope = tenant.Begin(s.Activity);
            await using var db = fixture.CreateWith(tenant, counter).Db;

            var constructor = handler.GetConstructors().Single();
            var arguments = new List<object>();
            foreach (var parameter in constructor.GetParameters())
            {
                if (parameter.ParameterType == typeof(Bmp.Application.Abstractions.IAppDbContext)) { arguments.Add(db); }
                else if (parameter.ParameterType == typeof(Bmp.Application.Abstractions.ITenantContext)) { arguments.Add(tenant); }
                else if (parameter.ParameterType == typeof(Bmp.Application.Abstractions.IClock)) { arguments.Add(fixture.Clock); }
                else { arguments.Clear(); break; } // needs a service this test does not build
            }

            if (arguments.Count != constructor.GetParameters().Length)
            {
                continue;
            }

            var contract = handler.GetInterfaces().Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Bmp.Application.Abstractions.Messaging.IHandler<,>));
            var queryType = contract.GetGenericArguments()[0];
            var queryConstructor = queryType.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
            if (queryConstructor.GetParameters().Any(p => !p.IsOptional && !(Nullable.GetUnderlyingType(p.ParameterType) is not null || !p.ParameterType.IsValueType)))
            {
                continue; // a query with required values needs real input
            }

            var queryArguments = queryConstructor.GetParameters().Select(p => p.IsOptional ? p.DefaultValue : null).ToArray();
            if (queryArguments.Zip(queryConstructor.GetParameters()).Any(x => x.First is null && x.Second.ParameterType.IsValueType && Nullable.GetUnderlyingType(x.Second.ParameterType) is null))
            {
                continue;
            }

            var query = queryConstructor.Invoke(queryArguments);
            var instance = constructor.Invoke([.. arguments]);
            var task = (Task)contract.GetMethod("HandleAsync")!.Invoke(instance, [query, CancellationToken.None])!;
            await task;
            counts[handler.Name] = counter.Count;
        }

        return counts;
    }

    [Fact]
    public async Task A_hundred_invoices_issued_by_parallel_workers_stay_gapless_and_the_reports_stay_fast()
    {
        // Plan 12 load test (issue, stock posting, reports): eight workers issue invoices at once against one stock line and one numbering series.
        var s = await Setup();
        var day = Today;
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var drafts = new List<Guid>();
        for (var n = 0; n < 100; n++)
        {
            drafts.Add(await Draft(s, s.Vat, 1m, day));
        }

        var created = watch.Elapsed;
        var results = new System.Collections.Concurrent.ConcurrentBag<Result>();
        await Parallel.ForEachAsync(drafts, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (id, _) =>
            results.Add(await _host.Run<IssueSalesInvoiceCommand, Result>(s.Owner, new IssueSalesInvoiceCommand(id), s.Activity)));
        var issued = watch.Elapsed - created;

        results.Count(r => r.IsSuccess).ShouldBe(100, string.Join(", ", results.Where(r => r.IsFailure).Select(r => r.Error!.Code).Distinct()));
        await using var db = fixture.Create(s.Activity).Db;
        var numbers = (await db.Set<SalesInvoice>().Where(i => i.Status != SalesInvoiceStatus.Draft).Select(i => i.Number!.Value).ToListAsync()).Order().ToList();
        numbers.ShouldBe(Enumerable.Range((int)numbers[0], 100).Select(x => (long)x)); // no gap and no duplicate under contention (INV-3)
        (await db.Set<Bmp.Domain.Inventory.StockBalance>().ToListAsync()).Sum(b => b.Quantity.Value).ShouldBe(1000m - 100m); // each invoice took one unit, none twice

        var reports = System.Diagnostics.Stopwatch.StartNew();
        await Counts(s);
        reports.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20), "four reports over 100 invoices");
        issued.ShouldBeLessThan(TimeSpan.FromMinutes(3), $"100 issues by 8 workers took {issued}");
    }

    private async Task<Dictionary<string, int>> Counts(Scene s)
    {
        var counts = new Dictionary<string, int>();

        async Task Measure(string name, Func<Bmp.Application.Abstractions.IAppDbContext, TenantContext, Task> run)
        {
            var counter = new QueryCounter();
            var tenant = new TenantContext();
            using var scope = tenant.Begin(s.Activity);
            await using var db = fixture.CreateWith(tenant, counter).Db;
            await run(db, tenant);
            counts[name] = counter.Count;
        }

        await Measure("tax", (db, _) => new TaxReportHandler(db).HandleAsync(new TaxReportQuery(From, To)));
        await Measure("snapshot", (db, t) => new FinanceSnapshotHandler(db, t, fixture.Clock).HandleAsync(new FinanceSnapshotQuery()));
        await Measure("ageing", (db, t) => new AgeingHandler(db, t, fixture.Clock).HandleAsync(new AgeingQuery(AgeingKind.Receivables)));
        await Measure("cashbook", (db, _) => new CashBookHandler(db).HandleAsync(new CashBookQuery(s.Cash, From, To)));
        return counts;
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(
        Guid Activity, Guid Owner, Guid Cashier, Guid Branch, Guid Warehouse, Guid Customer, Guid Supplier, Guid Product, Guid Vat, Guid Zero, Guid Exempt, Guid Cash, Guid PurchaseInvoice);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Report Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, null, null, null, null, null, null, null), CustomerType.Business, null), activity)).Value;
        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var cash = (await _host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            owner, new CreateFinancialAccountCommand(FinancialAccountType.Cash, null, "CASH", "Cash", null, null, null, null, 0m), activity)).Value;
        var scene = new Scene(
            activity, owner, await AddMember(activity, SystemRoles.Cashier), warehouse.BranchId, warehouse.Id, customer, supplier, Guid.Empty,
            taxes.Single(t => t.Code == "VAT-STD").Id, taxes.Single(t => t.Code == "VAT-ZERO").Id, taxes.Single(t => t.Code == "VAT-EXEMPT").Id, cash, Guid.Empty);
        var pcs = await Pcs(scene);
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, 15m, null), activity)).Value;
        scene = scene with { Product = product };
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            owner, new CreatePurchaseInvoiceCommand(
                scene.Branch, supplier, "SI-1", Day, Day, null, scene.Warehouse, null, null, [new PurchaseInvoiceLine(product, null, pcs, 1000m, 10m, 0m, scene.Vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(owner, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        (await _host.Run<CreateExpenseCategoryCommand, Result<Guid>>(owner, new CreateExpenseCategoryCommand("RENT", "Rent", null), activity)).IsSuccess.ShouldBeTrue();
        (await _host.Run<CreateIncomeCategoryCommand, Result<Guid>>(owner, new CreateIncomeCategoryCommand("OTHER", "Other", null), activity)).IsSuccess.ShouldBeTrue();
        return scene with { PurchaseInvoice = purchase };
    }

    private async Task<Guid> Draft(Scene s, Guid tax, decimal quantity, DateOnly day)
    {
        // TAX-3: an exempt line names why. The reason changes no figure.
        Guid? reason = tax == s.Exempt
            ? (await _host.Run<CreateExemptionReasonCommand, Result<Guid>>(s.Owner, new CreateExemptionReasonCommand($"R{Guid.NewGuid():N}"[..12], "Exported goods", null), s.Activity)).Value
            : null;
        return (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Owner, new CreateSalesInvoiceCommand(s.Branch, s.Customer, day, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), quantity, null, 0m, tax, null, reason)]), s.Activity)).Value;
    }

    private async Task<Guid> Invoice(Scene s, Guid tax, decimal quantity, DateOnly day)
    {
        var id = await Draft(s, tax, quantity, day);
        (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Owner, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private Task<Guid> Draft(Scene s) => Draft(s, s.Vat, 3m, Day);

    private async Task Cancelled(Scene s)
    {
        var id = await Invoice(s, s.Vat, 3m, Day);
        (await _host.Run<CancelSalesInvoiceCommand, Result>(s.Owner, new CancelSalesInvoiceCommand(id, "Wrong customer"), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task Return(Scene s, Guid invoice, decimal quantity)
    {
        var item = (await _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Owner, new GetSalesInvoiceQuery(invoice), s.Activity)).Value.Lines.Single().Id;
        var id = (await _host.Run<CreateSalesReturnCommand, Result<Guid>>(
            s.Owner, new CreateSalesReturnCommand(invoice, s.Warehouse, Day, null, [new SalesReturnLine(item, quantity, true, null)]), s.Activity)).Value;
        (await _host.Run<PostSalesReturnCommand, Result>(s.Owner, new PostSalesReturnCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task PurchaseReturn(Scene s, decimal quantity)
    {
        var item = (await _host.Run<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(s.Owner, new GetPurchaseInvoiceQuery(s.PurchaseInvoice), s.Activity)).Value.Lines.Single().Id;
        var id = (await _host.Run<CreatePurchaseReturnCommand, Result<Guid>>(
            s.Owner, new CreatePurchaseReturnCommand(s.PurchaseInvoice, s.Warehouse, Day, null, [new PurchaseReturnLine(item, quantity, null)]), s.Activity)).Value;
        (await _host.Run<PostPurchaseReturnCommand, Result>(s.Owner, new PostPurchaseReturnCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task<Guid> Expense(Scene s, decimal amount)
    {
        var category = (await _host.Run<ListExpenseCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>>(s.Owner, new ListExpenseCategoriesQuery(), s.Activity)).Value.Single().Id;
        var id = (await _host.Run<CreateExpenseCommand, Result<Guid>>(s.Owner, new CreateExpenseCommand(s.Branch, category, null, s.Cash, Day, amount, s.Vat, "Rent"), s.Activity)).Value;
        (await _host.Run<PostExpenseCommand, Result>(s.Owner, new PostExpenseCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Guid> Income(Scene s, decimal amount)
    {
        var category = (await _host.Run<ListIncomeCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>>(s.Owner, new ListIncomeCategoriesQuery(), s.Activity)).Value.Single().Id;
        var id = (await _host.Run<CreateIncomeCommand, Result<Guid>>(s.Owner, new CreateIncomeCommand(s.Branch, category, null, s.Cash, Day, amount, s.Vat, "Rent income"), s.Activity)).Value;
        (await _host.Run<PostIncomeCommand, Result>(s.Owner, new PostIncomeCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task Receive(Scene s, decimal amount, Guid invoice) =>
        (await _host.Run<ReceivePaymentCommand, Result<Guid>>(
            s.Owner, new ReceivePaymentCommand(s.Customer, s.Branch, s.Cash, PaymentMethodKind.Cash, amount, null, null, null, null, null, [new AllocationInput(invoice, amount)]), s.Activity)).IsSuccess.ShouldBeTrue();

    private Task<Result<TaxReport>> Tax(Scene s, DateOnly from, DateOnly to, Guid? branch = null) =>
        _host.Run<TaxReportQuery, Result<TaxReport>>(s.Owner, new TaxReportQuery(from, to, branch), s.Activity);

    private async Task<Guid> Pcs(Scene s) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
