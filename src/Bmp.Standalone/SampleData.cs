using System.Security.Claims;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Hr;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Hr;
using Bmp.Domain.Inventory;

namespace Bmp.Standalone;

/// <summary>What the sample data added, one line per kind of record.</summary>
public sealed record SampleDataReport(IReadOnlyList<(string Kind, int Count)> Added, int Skipped);

/// <summary>
/// Fills the Activity the signed-in person is working in with sample records for every service (at least twenty each), so a new machine
/// has something to look at: the catalogue, customers, suppliers, branches and warehouses, money accounts, stock, purchases, sales,
/// payments, returns, expenses and income, transfers, adjustments and counts.
/// It goes through the same handlers the screens use, as that person, so every rule and every permission applies. A step that a rule
/// refuses on purpose (the person who wrote a document may not approve it unless the Activity allows it) leaves the document where it
/// stands, as it would on the screen, and is counted in <see cref="SampleDataReport.Skipped"/>.
/// </summary>
public sealed class SampleDataBuilder(IServiceProvider services, ActivityAutoSetup setup, IClock clock, IHttpContextAccessor http)
{
    private const int Many = 24; // "at least 20", with a margin for a step a rule refuses

    private readonly Dictionary<string, int> _added = [];
    private int _skipped;
    private CancellationToken _ct;

    // Amounts are kept to three decimals by construction (the money type refuses more), so no rounding is needed.
    private static decimal Cost(decimal price) => decimal.Truncate(price * 700m) / 1000m;

    private static decimal Share(decimal total, decimal permille) => decimal.Truncate(total * permille) / 1000m;

    private DateOnly Today => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    public async Task<bool> AlreadyLoadedAsync(CancellationToken cancellationToken)
    {
        var customers = await Send<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>>(new ListCustomersQuery("SMP-C-001"), cancellationToken);
        return customers.IsSuccess && customers.Value.Any(c => c.Code.StartsWith("SMP-", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<SampleDataReport> BuildAsync(CancellationToken cancellationToken)
    {
        _ct = cancellationToken;
        _added.Clear();
        _skipped = 0;

        // The Professional plan: every service and no limits, so the whole platform has something in it (as for the demonstration companies).
        if (Guid.TryParse(http.HttpContext?.User.FindFirstValue(BmpClaims.ActivityId), out var activity))
        {
            await setup.ChangePlanAsync(activity, "PRO_Y", cancellationToken);
        }

        var branches = Ok(await Send<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>(new ListBranchesQuery()), "branches");
        var mainBranch = branches.FirstOrDefault(b => b.IsMain) ?? branches[0];
        var warehouses = Ok(await Send<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(new ListWarehousesQuery()), "warehouses");
        var main = warehouses.First(w => w.BranchId == mainBranch.Id);
        var units = Ok(await Send<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(new ListUnitsQuery()), "units");
        var piece = units.Single(u => u.Code == "PCS").Id;
        var hour = units.Single(u => u.Code == "HR").Id;
        var vat = Ok(await Send<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(new ListTaxesQuery()), "taxes").Single(t => t.Code == "VAT-STD").Id;

        var categories = await CategoriesAsync();
        await UnitsAsync();
        var branchIds = await BranchesAsync(mainBranch);
        var extraWarehouses = await WarehousesAsync(branchIds);
        var (goods, services_) = await ProductsAsync(categories, piece, hour, vat);
        var customers = await CustomersAsync();
        var suppliers = await SuppliersAsync();
        var (cash, bank) = await AccountsAsync();

        await StockAsync(main.Id, extraWarehouses, goods, piece);
        var purchases = await PurchasesAsync(mainBranch.Id, main.Id, suppliers, goods, piece, vat, bank);
        var sales = await SalesAsync(mainBranch.Id, main.Id, customers, goods, services_, piece, hour, vat, cash, bank);
        await ReturnsAsync(main.Id, sales, purchases);
        await MoneyAsync(mainBranch.Id, suppliers, customers, cash, bank, vat);
        await StockMovementsAsync(main.Id, extraWarehouses, goods, piece);
        await HrAsync(mainBranch.Id, cash.Concat(bank).ToList());

        return new SampleDataReport(_added.Select(a => (a.Key, a.Value)).ToList(), _skipped);
    }

    // ---- catalogue and parties -----------------------------------------------------------------------------------------------------

    private static readonly (string En, string Ar)[] CategoryNames =
    [
        ("Computers", "الحواسيب"), ("Phones and tablets", "الهواتف والأجهزة اللوحية"), ("Accessories", "الإكسسوارات"), ("Networking", "الشبكات"),
        ("Printers and ink", "الطابعات والأحبار"), ("Office furniture", "أثاث المكاتب"), ("Stationery", "القرطاسية"), ("Paper", "الورق"),
        ("Cleaning supplies", "مواد التنظيف"), ("Kitchen and pantry", "المطبخ والمؤن"), ("Beverages", "المشروبات"), ("Snacks", "الوجبات الخفيفة"),
        ("Tools", "العدد والأدوات"), ("Electrical", "الكهربائيات"), ("Lighting", "الإضاءة"), ("Safety equipment", "معدات السلامة"),
        ("Packaging", "التغليف"), ("Cables and adapters", "الكابلات والمحولات"), ("Storage devices", "وحدات التخزين"), ("Services", "الخدمات"),
        ("Maintenance", "الصيانة"), ("Spare parts", "قطع الغيار"),
    ];

    private async Task<List<Guid>> CategoriesAsync()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < CategoryNames.Length; i++)
        {
            ids.Add(Add("Categories", Ok(await Send<CreateCategoryCommand, Result<Guid>>(
                new CreateCategoryCommand(null, $"SMP-CAT-{i + 1:00}", CategoryNames[i].En, CategoryNames[i].Ar)), "category")));
        }

        return ids;
    }

    private async Task UnitsAsync()
    {
        (string Code, string En, string Ar, bool Fraction)[] more =
        [
            ("DZN", "Dozen", "دزينة", false), ("CTN", "Carton", "كرتون", false), ("PKT", "Packet", "علبة صغيرة", false), ("KG", "Kilogram", "كيلوجرام", true),
            ("GM", "Gram", "جرام", true), ("LTR", "Litre", "لتر", true), ("ML", "Millilitre", "مللي لتر", true), ("MTR", "Metre", "متر", true),
            ("CM", "Centimetre", "سنتيمتر", true), ("SET", "Set", "طقم", false), ("PAIR", "Pair", "زوج", false), ("BAG", "Bag", "كيس", false),
            ("BTL", "Bottle", "زجاجة", false), ("CAN", "Can", "علبة معدنية", false), ("TUBE", "Tube", "أنبوب", false), ("SHT", "Sheet", "ورقة", false),
            ("PLT", "Pallet", "منصة", false), ("DAY", "Day", "يوم", false), ("MON", "Month", "شهر", false), ("TRIP", "Trip", "رحلة", false),
        ];
        foreach (var (code, en, ar, fraction) in more)
        {
            Add("Units", Ok(await Send<CreateUnitCommand, Result<Guid>>(new CreateUnitCommand("SMP-" + code, en, ar, fraction)), "unit " + code));
        }
    }

    private async Task<List<Guid>> BranchesAsync(BranchView main)
    {
        var ids = new List<Guid> { main.Id };
        string[] cities = ["Muscat", "Seeb", "Sohar", "Salalah", "Nizwa", "Sur", "Ibri", "Barka", "Rustaq", "Buraimi", "Khasab", "Bahla", "Adam", "Samail", "Ibra", "Saham", "Shinas", "Liwa", "Duqm", "Haima", "Mahdha", "Sinaw"];
        for (var i = 0; i < 21; i++)
        {
            ids.Add(Add("Branches", Ok(await Send<CreateBranchCommand, Result<Guid>>(new CreateBranchCommand(
                $"SMP-B{i + 1:00}", $"{cities[i]} Branch", $"فرع {cities[i]}", $"+968 24{i:00} {1000 + i * 37}", $"Street {i + 1}", cities[i])), "branch")));
        }

        return ids;
    }

    private async Task<List<Guid>> WarehousesAsync(IReadOnlyList<Guid> branchIds)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < Many; i++)
        {
            ids.Add(Add("Warehouses", Ok(await Send<CreateWarehouseCommand, Result<Guid>>(new CreateWarehouseCommand(
                branchIds[i % branchIds.Count], $"SMP-WH-{i + 1:00}", $"Store {i + 1}", $"مستودع {i + 1}", null)), "warehouse")));
        }

        return ids;
    }

    private static readonly (string Sku, string En, string Ar, decimal Price)[] GoodsList =
    [
        ("LAP-15", "Business laptop 15\"", "لابتوب أعمال 15 بوصة", 250m), ("LAP-14", "Ultrabook 14\"", "لابتوب خفيف 14 بوصة", 420m), ("PHN-A1", "Smartphone A1", "هاتف ذكي A1", 130m),
        ("PHN-B2", "Smartphone B2", "هاتف ذكي B2", 210m), ("TAB-10", "Tablet 10\"", "جهاز لوحي 10 بوصة", 95m), ("MSE-01", "Wireless mouse", "فأرة لاسلكية", 6.5m),
        ("KBD-01", "Mechanical keyboard", "لوحة مفاتيح ميكانيكية", 18m), ("MON-24", "24\" monitor", "شاشة 24 بوصة", 95m), ("MON-27", "27\" monitor", "شاشة 27 بوصة", 140m),
        ("CBL-C1", "USB-C cable 1 m", "كابل USB-C بطول متر", 2.2m), ("CBL-H2", "HDMI cable 2 m", "كابل HDMI بطول مترين", 3.5m), ("RTR-01", "Wi-Fi router", "راوتر واي فاي", 28m),
        ("SWT-08", "8-port switch", "سويتش 8 منافذ", 22m), ("PRN-L1", "Laser printer", "طابعة ليزر", 160m), ("INK-B1", "Black toner", "حبر تونر أسود", 32m),
        ("PPR-A4", "A4 paper ream", "رزمة ورق A4", 2.1m), ("PPR-A3", "A3 paper ream", "رزمة ورق A3", 4.4m), ("CHR-01", "Office chair", "كرسي مكتب", 45m),
        ("DSK-01", "Office desk", "مكتب", 80m), ("PEN-50", "Ballpoint pens box", "علبة أقلام حبر", 5m), ("NBK-A5", "Notebook A5", "دفتر A5", 0.9m),
        ("CLN-01", "Floor cleaner 1 L", "منظف أرضيات 1 لتر", 1.8m), ("WTR-12", "Water bottles (12)", "مياه معبأة (12)", 1.6m), ("JCE-06", "Juice (6)", "عصير (6)", 2.4m),
        ("SNK-12", "Snack box (12)", "علبة وجبات خفيفة (12)", 3.2m), ("DRL-01", "Cordless drill", "مثقاب لاسلكي", 55m), ("LMP-LED", "LED lamp", "مصباح LED", 1.2m),
        ("HLM-01", "Safety helmet", "خوذة سلامة", 4.5m), ("TAP-48", "Packing tape", "شريط تغليف", 0.7m), ("USB-64", "USB flash drive 64 GB", "ذاكرة فلاش 64 جيجا", 5.5m),
        ("SSD-1T", "SSD 1 TB", "قرص SSD سعة 1 تيرا", 62m), ("HDD-2T", "External HDD 2 TB", "قرص خارجي 2 تيرا", 58m), ("BAT-AA", "AA batteries (4)", "بطاريات AA (4)", 1.5m),
    ];

    private static readonly (string Sku, string En, string Ar, decimal Price)[] ServiceList =
    [
        ("SRV-INS", "Installation service", "خدمة تركيب", 15m), ("SRV-REP", "Repair service", "خدمة إصلاح", 12m), ("SRV-MNT", "Monthly maintenance", "صيانة شهرية", 40m),
        ("SRV-CNS", "Consulting hour", "ساعة استشارة", 25m), ("SRV-TRN", "Training session", "جلسة تدريب", 60m), ("SRV-DLV", "Delivery", "توصيل", 3m),
        ("SRV-SUP", "Support plan", "خطة دعم فني", 90m), ("SRV-CFG", "Configuration", "ضبط وإعداد", 10m), ("SRV-DAT", "Data backup", "نسخ احتياطي للبيانات", 8m),
        ("SRV-NET", "Network cabling", "تمديد شبكات", 35m),
    ];

    private async Task<(List<(Guid Id, decimal Price)> Goods, List<(Guid Id, decimal Price)> Services)> ProductsAsync(IReadOnlyList<Guid> categories, Guid piece, Guid hour, Guid vat)
    {
        async Task<Guid> Make(string sku, string en, string ar, decimal price, bool goods, int index) =>
            Add("Products", Ok(await Send<CreateProductCommand, Result<Guid>>(new CreateProductCommand(
                new ProductInput("SMP-" + sku, en, ar, goods ? ProductType.Goods : ProductType.Service, categories[index % categories.Count], goods ? piece : hour, vat, goods, goods ? 5m : null),
                null, price, null)), "product " + sku));

        var goodsIds = new List<(Guid, decimal)>();
        for (var i = 0; i < GoodsList.Length; i++)
        {
            var g = GoodsList[i];
            goodsIds.Add((await Make(g.Sku, g.En, g.Ar, g.Price, true, i), g.Price));
        }

        var serviceIds = new List<(Guid, decimal)>();
        for (var i = 0; i < ServiceList.Length; i++)
        {
            var s = ServiceList[i];
            serviceIds.Add((await Make(s.Sku, s.En, s.Ar, s.Price, false, GoodsList.Length + i), s.Price));
        }

        return (goodsIds, serviceIds);
    }

    private static readonly (string En, string Ar)[] CustomerNames =
    [
        ("Gulf Electronics LLC", "الخليج للإلكترونيات"), ("Muscat Schools Co", "مدارس مسقط"), ("Al Amal Private School", "مدرسة الأمل الخاصة"), ("Dar Al Salam Restaurant", "مطعم دار السلام"),
        ("Sohar Real Estate", "صحار للعقارات"), ("Muscat Medical Center", "مركز مسقط الطبي"), ("Blue Wave Trading", "الموجة الزرقاء للتجارة"), ("Al Faisal Contracting", "الفيصل للمقاولات"),
        ("Oman Fresh Foods", "عُمان للأغذية الطازجة"), ("Sunrise Hotel", "فندق الشروق"), ("Capital Law Office", "مكتب العاصمة للمحاماة"), ("Desert Rose Cafe", "مقهى وردة الصحراء"),
        ("Nizwa Auto Parts", "نزوى لقطع الغيار"), ("Salalah Marine Services", "صلالة للخدمات البحرية"), ("Green Valley Farm", "مزرعة الوادي الأخضر"), ("Al Noor Pharmacy", "صيدلية النور"),
        ("Sur Fishing Company", "شركة صور للصيد"), ("Barka Builders", "بركاء للإنشاءات"), ("Falcon Logistics", "الصقر للخدمات اللوجستية"), ("Pearl Jewellery", "اللؤلؤة للمجوهرات"),
        ("Rustaq Dates Factory", "مصنع تمور الرستاق"), ("Seeb Print House", "دار سيب للطباعة"), ("Muttrah Souq Traders", "تجار سوق مطرح"), ("Ibri Agricultural Co", "إبري الزراعية"),
    ];

    private async Task<List<Guid>> CustomersAsync()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < CustomerNames.Length; i++)
        {
            var business = i % 5 != 4;
            ids.Add(Add("Customers", Ok(await Send<CreateCustomerCommand, Result<Guid>>(new CreateCustomerCommand(
                new PartyInput($"SMP-C-{i + 1:000}", CustomerNames[i].En, CustomerNames[i].Ar, business ? $"OM11000{77000 + i}" : null, $"+968 9{100 + i}{2000 + i * 13}", null, null,
                    i % 2 == 0 ? "Muscat" : "Sohar", null, business ? 30 : 0),
                business ? CustomerType.Business : CustomerType.Individual, business ? 5000m : 0m)), "customer")));
        }

        return ids;
    }

    private static readonly (string En, string Ar)[] SupplierNames =
    [
        ("Tech Source LLC", "مصدر التقنية"), ("Gulf Peripherals", "الخليج للملحقات"), ("Global Imports Oman", "الاستيراد العالمي عُمان"), ("Paper Trade Gulf", "الخليج لتجارة الورق"),
        ("Office Mart", "مارت المكاتب"), ("Prime Furniture", "برايم للأثاث"), ("Fresh Beverages Co", "شركة المشروبات الطازجة"), ("Snack Distribution", "توزيع الوجبات الخفيفة"),
        ("Clean Pro Supplies", "كلين برو للمستلزمات"), ("PowerTools Oman", "باور تولز عُمان"), ("Bright Lighting", "الإضاءة المشرقة"), ("SafeWork Equipment", "سيف وورك للمعدات"),
        ("PackIt Packaging", "باك إت للتغليف"), ("CableWorld", "عالم الكابلات"), ("DataStore Trading", "داتا ستور للتجارة"), ("Mobile Hub", "مركز الجوال"),
        ("NetLink Systems", "نت لينك للأنظمة"), ("InkJet Supplies", "مستلزمات الحبر"), ("Al Wafa Stationery", "الوفاء للقرطاسية"), ("Muscat Wholesale", "مسقط للجملة"),
        ("Sohar Cash and Carry", "صحار كاش آند كاري"), ("Dhofar Distribution", "ظفار للتوزيع"), ("Oman Spare Parts", "عُمان لقطع الغيار"), ("Star Maintenance Co", "ستار للصيانة"),
    ];

    private async Task<List<Guid>> SuppliersAsync()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < SupplierNames.Length; i++)
        {
            ids.Add(Add("Suppliers", Ok(await Send<CreateSupplierCommand, Result<Guid>>(new CreateSupplierCommand(
                new PartyInput($"SMP-S-{i + 1:000}", SupplierNames[i].En, SupplierNames[i].Ar, $"OM11000{88000 + i}", $"+968 24{300 + i}{1000 + i * 17}", null, null, "Muscat", null, i % 3 == 0 ? 45 : 30),
                $"Bank Muscat 0456 {1000 + i}")), "supplier")));
        }

        return ids;
    }

    private async Task<(List<Guid> Cash, List<Guid> Bank)> AccountsAsync()
    {
        var cash = new List<Guid>();
        var bank = new List<Guid>();
        for (var i = 0; i < 10; i++)
        {
            cash.Add(Add("Money accounts", Ok(await Send<CreateFinancialAccountCommand, Result<Guid>>(new CreateFinancialAccountCommand(
                FinancialAccountType.Cash, null, $"SMP-CASH-{i + 1:00}", $"Cash box {i + 1}", $"صندوق {i + 1}", null, null, null, 500m)), "cash account")));
            bank.Add(Add("Money accounts", Ok(await Send<CreateFinancialAccountCommand, Result<Guid>>(new CreateFinancialAccountCommand(
                FinancialAccountType.Bank, null, $"SMP-BANK-{i + 1:00}", $"Bank account {i + 1}", $"حساب بنكي {i + 1}", "Bank Muscat", $"0123{456700 + i}", null, 20000m)), "bank account")));
        }

        return (cash, bank);
    }

    // ---- stock, purchases and sales ------------------------------------------------------------------------------------------------

    private async Task StockAsync(Guid main, IReadOnlyList<Guid> others, List<(Guid Id, decimal Price)> goods, Guid piece)
    {
        StockLineInput Line(int i, decimal quantity) => new(goods[i].Id, null, piece, quantity, Cost(goods[i].Price), null);

        Ok(await Send<PostOpeningBalanceCommand, Result<Guid>>(new PostOpeningBalanceCommand(main, goods.Select((_, i) => Line(i, 400)).ToList())), "opening stock");
        Add("Opening stock", 1);

        // Every other warehouse holds a few things, so a transfer, a count and an adjustment each have something to work with.
        for (var w = 0; w < others.Count; w++)
        {
            Try(await Send<PostOpeningBalanceCommand, Result<Guid>>(new PostOpeningBalanceCommand(
                others[w], [Line(w % goods.Count, 40), Line((w + 7) % goods.Count, 25), Line((w + 13) % goods.Count, 15)])), "Opening stock");
        }
    }

    private async Task<List<Guid>> PurchasesAsync(Guid branch, Guid warehouse, IReadOnlyList<Guid> suppliers, List<(Guid Id, decimal Price)> goods, Guid piece, Guid vat, IReadOnlyList<Guid> bank)
    {
        var posted = new List<Guid>();
        for (var i = 0; i < Many; i++)
        {
            var supplier = suppliers[i % suppliers.Count];
            var a = goods[i % goods.Count];
            var b = goods[(i + 11) % goods.Count];

            var order = Try(await Send<CreatePurchaseOrderCommand, Result<Guid>>(new CreatePurchaseOrderCommand(
                branch, supplier, warehouse, Today.AddDays(-40 + i), Today.AddDays(-30 + i), $"Sample order {i + 1} - طلب شراء تجريبي {i + 1}",
                [new PurchaseLine(a.Id, piece, 20 + i, Cost(a.Price)), new PurchaseLine(b.Id, piece, 10, Cost(b.Price))])), "Purchase orders");
            if (order is { } orderId)
            {
                Try(await Send<ApprovePurchaseOrderCommand, Result>(new ApprovePurchaseOrderCommand(orderId)), null);
            }

            var date = Today.AddDays(-50 + i * 2);
            var invoice = Try(await Send<CreatePurchaseInvoiceCommand, Result<Guid>>(new CreatePurchaseInvoiceCommand(
                branch, supplier, $"SMP-SUP-{i + 1:0000}", date, date, null, warehouse, null, "Sample supplier invoice - فاتورة مورد تجريبية",
                [new PurchaseInvoiceLine(a.Id, null, piece, 30 + i, Cost(a.Price), 0m, vat, null, null),
                 new PurchaseInvoiceLine(b.Id, null, piece, 12, Cost(b.Price), 0m, vat, null, null)])), null);
            if (invoice is { } invoiceId && Try(await Send<PostPurchaseInvoiceCommand, Result>(new PostPurchaseInvoiceCommand(invoiceId)), "Purchase invoices"))
            {
                posted.Add(invoiceId);
                if (i < 20)
                {
                    var total = Ok(await Send<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(new GetPurchaseInvoiceQuery(invoiceId)), "read the purchase invoice").Total;
                    var amount = i % 3 == 0 ? total : Share(total, 500m);
                    Try(await Send<DisbursePaymentCommand, Result<Guid>>(new DisbursePaymentCommand(
                        supplier, branch, bank[i % bank.Count], PaymentMethodKind.Bank, amount, date.AddDays(10), $"SMP-TRF-{i + 1:000}", null, null, null,
                        [new AllocationInput(invoiceId, amount)])), "Supplier payments");
                }
            }
        }

        return posted;
    }

    private async Task<List<Guid>> SalesAsync(
        Guid branch, Guid warehouse, IReadOnlyList<Guid> customers, List<(Guid Id, decimal Price)> goods, List<(Guid Id, decimal Price)> services_,
        Guid piece, Guid hour, Guid vat, IReadOnlyList<Guid> cash, IReadOnlyList<Guid> bank)
    {
        var issued = new List<Guid>();
        for (var i = 0; i < 30; i++)
        {
            var customer = customers[i % customers.Count];
            var a = goods[(i * 3) % goods.Count];
            var b = goods[(i * 3 + 5) % goods.Count];
            var date = Today.AddDays(-58 + i * 2);
            var lines = new List<SalesInvoiceLine>
            {
                new(a.Id, null, piece, 1 + i % 4, null, i % 5 == 0 ? 2m : 0m, vat, null),
                new(b.Id, null, piece, 2 + i % 3, null, 0m, vat, null),
            };
            if (i % 4 == 0)
            {
                lines.Add(new SalesInvoiceLine(services_[i % services_.Count].Id, null, hour, 1 + i % 2, null, 0m, vat, null));
            }

            var id = Try(await Send<CreateSalesInvoiceCommand, Result<Guid>>(new CreateSalesInvoiceCommand(
                branch, customer, date, null, warehouse, $"Sample sale {i + 1} - بيع تجريبي {i + 1}", lines)), null);
            if (id is { } invoiceId && Try(await Send<IssueSalesInvoiceCommand, Result>(new IssueSalesInvoiceCommand(invoiceId)), "Sales invoices"))
            {
                issued.Add(invoiceId);
                if (i < 24)
                {
                    var total = Ok(await Send<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(new GetSalesInvoiceQuery(invoiceId)), "read the sales invoice").Total;
                    var amount = i % 3 == 0 ? total : Share(total, 600m);
                    var inCash = i % 2 == 0;
                    Try(await Send<ReceivePaymentCommand, Result<Guid>>(new ReceivePaymentCommand(
                        customer, branch, inCash ? cash[i % cash.Count] : bank[i % bank.Count], inCash ? PaymentMethodKind.Cash : PaymentMethodKind.Bank, amount,
                        date.AddDays(3), $"SMP-RCT-{i + 1:000}", null, null, null, [new AllocationInput(invoiceId, amount)])), "Customer receipts");
                }
            }
        }

        // A few drafts left open, as a person would leave a quote.
        for (var i = 0; i < 3; i++)
        {
            Try(await Send<CreateSalesInvoiceCommand, Result<Guid>>(new CreateSalesInvoiceCommand(
                branch, customers[i], Today, null, warehouse, $"Sample draft {i + 1} - مسودة تجريبية {i + 1}", [new SalesInvoiceLine(goods[i].Id, null, piece, 3, null, 0m, vat, null)])), "Sales invoices");
        }

        return issued;
    }

    private async Task ReturnsAsync(Guid warehouse, IReadOnlyList<Guid> sales, IReadOnlyList<Guid> purchases)
    {
        for (var i = 0; i < Math.Min(Many, sales.Count); i++)
        {
            var invoice = Ok(await Send<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(new GetSalesInvoiceQuery(sales[i])), "read the sales invoice");
            var goodsLines = invoice.Lines.Where(l => l.ProductId is not null).ToList();
            if (goodsLines.Count == 0)
            {
                continue;
            }

            var returned = Try(await Send<CreateSalesReturnCommand, Result<Guid>>(new CreateSalesReturnCommand(
                sales[i], warehouse, null, "Sample return - مرتجع تجريبي", [new SalesReturnLine(goodsLines[0].Id, 1, true, null)])), null);
            if (returned is { } returnId)
            {
                Try(await Send<PostSalesReturnCommand, Result>(new PostSalesReturnCommand(returnId)), "Sales returns");
            }

            // A price adjustment (credit note) on the second line of the invoice.
            if (goodsLines.Count > 1)
            {
                Try(await Send<IssuePriceAdjustmentCommand, Result<Guid>>(new IssuePriceAdjustmentCommand(sales[i], goodsLines[1].Id, 0.5m, "Sample price adjustment - تعديل سعر تجريبي", null)), "Credit notes");
            }
        }

        for (var i = 0; i < Math.Min(Many, purchases.Count); i++)
        {
            var invoice = Ok(await Send<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(new GetPurchaseInvoiceQuery(purchases[i])), "read the purchase invoice");
            var line = invoice.Lines.FirstOrDefault(l => l.ProductId is not null);
            if (line is null)
            {
                continue;
            }

            var returned = Try(await Send<CreatePurchaseReturnCommand, Result<Guid>>(new CreatePurchaseReturnCommand(
                purchases[i], warehouse, null, "Sample return - مرتجع تجريبي", [new PurchaseReturnLine(line.Id, 1, null)])), null);
            if (returned is { } returnId)
            {
                Try(await Send<PostPurchaseReturnCommand, Result>(new PostPurchaseReturnCommand(returnId)), "Purchase returns");
            }
        }
    }

    // ---- money that is not an invoice -------------------------------------------------------------------------------------------------

    private async Task MoneyAsync(Guid branch, IReadOnlyList<Guid> suppliers, IReadOnlyList<Guid> customers, IReadOnlyList<Guid> cash, IReadOnlyList<Guid> bank, Guid vat)
    {
        (string En, string Ar)[] expenseNames =
        [
            ("Rent", "إيجار"), ("Electricity", "كهرباء"), ("Water", "مياه"), ("Internet", "إنترنت"), ("Telephone", "هاتف"), ("Salaries", "رواتب"), ("Fuel", "وقود"),
            ("Vehicle maintenance", "صيانة المركبات"), ("Cleaning", "نظافة"), ("Insurance", "تأمين"), ("Advertising", "إعلانات"), ("Printing", "طباعة"),
            ("Travel", "سفر"), ("Hospitality", "ضيافة"), ("Government fees", "رسوم حكومية"), ("Bank charges", "رسوم بنكية"), ("Licences", "تراخيص"),
            ("Training", "تدريب"), ("Repairs", "إصلاحات"), ("Office supplies", "مستلزمات مكتبية"), ("Security", "حراسة"), ("Courier", "شحن"),
        ];
        (string En, string Ar)[] incomeNames =
        [
            ("Service fees", "رسوم خدمات"), ("Commission", "عمولات"), ("Rent received", "إيجارات مقبوضة"), ("Training fees", "رسوم تدريب"), ("Maintenance fees", "رسوم صيانة"),
            ("Delivery charges", "رسوم توصيل"), ("Installation fees", "رسوم تركيب"), ("Subscription", "اشتراكات"), ("Consulting", "استشارات"), ("Late payment fees", "غرامات تأخير"),
            ("Scrap sales", "بيع خردة"), ("Interest", "فوائد"), ("Grants", "منح"), ("Licence fees", "رسوم ترخيص"), ("Display space", "مساحات عرض"),
            ("Advertising income", "إيرادات إعلانات"), ("Repair fees", "رسوم إصلاح"), ("Rebates", "خصومات مكتسبة"), ("Warranty income", "إيرادات ضمان"), ("Other income", "إيرادات أخرى"),
            ("Event fees", "رسوم فعاليات"), ("Storage fees", "رسوم تخزين"),
        ];

        var expenseCategories = new List<Guid>();
        for (var i = 0; i < expenseNames.Length; i++)
        {
            expenseCategories.Add(Add("Expense categories", Ok(await Send<CreateExpenseCategoryCommand, Result<Guid>>(
                new CreateExpenseCategoryCommand($"SMP-E{i + 1:00}", expenseNames[i].En, expenseNames[i].Ar)), "expense category")));
        }

        var incomeCategories = new List<Guid>();
        for (var i = 0; i < incomeNames.Length; i++)
        {
            incomeCategories.Add(Add("Income categories", Ok(await Send<CreateIncomeCategoryCommand, Result<Guid>>(
                new CreateIncomeCategoryCommand($"SMP-I{i + 1:00}", incomeNames[i].En, incomeNames[i].Ar)), "income category")));
        }

        for (var i = 0; i < Many; i++)
        {
            var account = i % 2 == 0 ? cash[i % cash.Count] : bank[i % bank.Count];
            var expense = Try(await Send<CreateExpenseCommand, Result<Guid>>(new CreateExpenseCommand(
                branch, expenseCategories[i % expenseCategories.Count], i % 3 == 0 ? suppliers[i % suppliers.Count] : null, account,
                Today.AddDays(-55 + i * 2), 20m + i * 7.5m, i % 4 == 0 ? vat : null, $"Sample expense {i + 1} - مصروف تجريبي {i + 1}")), null);
            if (expense is { } expenseId)
            {
                Try(await Send<PostExpenseCommand, Result>(new PostExpenseCommand(expenseId)), "Expenses");
            }

            var income = Try(await Send<CreateIncomeCommand, Result<Guid>>(new CreateIncomeCommand(
                branch, incomeCategories[i % incomeCategories.Count], i % 3 == 0 ? customers[i % customers.Count] : null, account,
                Today.AddDays(-50 + i * 2), 15m + i * 6m, i % 4 == 0 ? vat : null, $"Sample income {i + 1} - إيراد تجريبي {i + 1}")), null);
            if (income is { } incomeId)
            {
                Try(await Send<PostIncomeCommand, Result>(new PostIncomeCommand(incomeId)), "Income");
            }
        }
    }

    // ---- transfers, adjustments and counts --------------------------------------------------------------------------------------------

    private async Task StockMovementsAsync(Guid main, IReadOnlyList<Guid> others, List<(Guid Id, decimal Price)> goods, Guid piece)
    {
        AdjustmentReason[] reasons = [AdjustmentReason.Damage, AdjustmentReason.Loss, AdjustmentReason.Expiry, AdjustmentReason.Correction, AdjustmentReason.Other];
        for (var i = 0; i < Many; i++)
        {
            var transfer = Try(await Send<CreateTransferCommand, Result<Guid>>(new CreateTransferCommand(
                main, others[i % others.Count], Today.AddDays(-20 + i), $"Sample transfer {i + 1} - تحويل تجريبي {i + 1}",
                [new TransferLine(goods[i % goods.Count].Id, piece, 2 + i % 5, null, null)])), null);
            if (transfer is { } transferId)
            {
                Add("Transfers", 1);
                if (Try(await Send<ApproveTransferCommand, Result>(new ApproveTransferCommand(transferId)), null))
                {
                    Try(await Send<PostTransferCommand, Result>(new PostTransferCommand(transferId)), null);
                }
            }

            var adjustment = Try(await Send<CreateAdjustmentCommand, Result<Guid>>(new CreateAdjustmentCommand(
                main, reasons[i % reasons.Length], $"Sample adjustment {i + 1} - تسوية تجريبية {i + 1}", [new StockLineInput(goods[(i + 3) % goods.Count].Id, null, piece, -1, null, null)])), null);
            if (adjustment is { } adjustmentId)
            {
                Add("Stock adjustments", 1);
                if (Try(await Send<SubmitAdjustmentCommand, Result>(new SubmitAdjustmentCommand(adjustmentId)), null))
                {
                    Try(await Send<ApproveAdjustmentCommand, Result>(new ApproveAdjustmentCommand(adjustmentId)), null);
                }
            }
        }

        // One count per warehouse, started; the counting itself is for a person with the goods in front of them.
        for (var i = 0; i < Many; i++)
        {
            var count = Try(await Send<CreateCountCommand, Result<Guid>>(new CreateCountCommand(others[i])), "Stock counts");
            if (count is { } countId)
            {
                Try(await Send<StartCountCommand, Result>(new StartCountCommand(countId)), null);
            }
        }
    }

    // ---- human resources ----------------------------------------------------------------------------------------------------------

    private static readonly (string En, string Ar, string Nationality, EmployeeGender Gender, decimal Basic, string Department, string Position)[] Staff =
    [
        ("Salim Al Balushi", "سالم البلوشي", "OM", EmployeeGender.Male, 900m, "MGT", "MGR"),
        ("Aisha Al Harthy", "عائشة الحارثي", "OM", EmployeeGender.Female, 650m, "ACC", "ACCT"),
        ("Khalid Al Rawahi", "خالد الرواحي", "OM", EmployeeGender.Male, 520m, "SAL", "REP"),
        ("Fatma Al Saidi", "فاطمة السعيدي", "OM", EmployeeGender.Female, 480m, "SAL", "REP"),
        ("Mohamed Hassan", "محمد حسن", "EG", EmployeeGender.Male, 700m, "ACC", "ACCT"),
        ("Rajesh Kumar", "راجيش كومار", "IN", EmployeeGender.Male, 420m, "OPS", "DRV"),
        ("Sunil Perera", "سونيل بيريرا", "LK", EmployeeGender.Male, 380m, "OPS", "CLK"),
        ("Maryam Al Kindi", "مريم الكندي", "OM", EmployeeGender.Female, 450m, "SAL", "CLK"),
        ("Yusuf Al Mamari", "يوسف المعمري", "OM", EmployeeGender.Male, 560m, "OPS", "DRV"),
        ("Anwar Hossain", "أنور حسين", "BD", EmployeeGender.Male, 350m, "OPS", "CLK"),
        ("Huda Al Lawati", "هدى اللواتي", "OM", EmployeeGender.Female, 600m, "MGT", "ACCT"),
        ("Said Al Hinai", "سعيد الهنائي", "OM", EmployeeGender.Male, 500m, "SAL", "REP"),
    ];

    private async Task HrAsync(Guid branch, IReadOnlyList<Guid> accounts)
    {
        var today = Today;
        var departments = new Dictionary<string, Guid>();
        foreach (var (code, en, ar) in new[] { ("MGT", "Management", "الإدارة"), ("SAL", "Sales", "المبيعات"), ("ACC", "Accounts", "الحسابات"), ("OPS", "Operations", "العمليات") })
        {
            if (Try(await Send<CreateDepartmentCommand, Result<Guid>>(new CreateDepartmentCommand("SMP-" + code, en, ar)), "الأقسام") is { } id)
            {
                departments[code] = id;
            }
        }

        var positions = new Dictionary<string, Guid>();
        foreach (var (code, en, ar) in new[] { ("MGR", "Manager", "مدير"), ("ACCT", "Accountant", "محاسب"), ("REP", "Sales representative", "مندوب مبيعات"), ("DRV", "Driver", "سائق"), ("CLK", "Clerk", "كاتب") })
        {
            if (Try(await Send<CreatePositionCommand, Result<Guid>>(new CreatePositionCommand("SMP-" + code, en, ar)), "المسميات الوظيفية") is { } id)
            {
                positions[code] = id;
            }
        }

        // Hired well before last month, so that a full month of pay can be built.
        var employees = new List<Guid>();
        for (var i = 0; i < Staff.Length; i++)
        {
            var (en, ar, nationality, gender, basic, department, position) = Staff[i];
            var hire = today.AddMonths(-14 - i % 5).AddDays(i);
            var details = new EmployeeDetails(
                en, ar, gender, new DateOnly(1985 + i % 12, 1 + i % 12, 1 + i), nationality, (10000000 + i * 1357).ToString(System.Globalization.CultureInfo.InvariantCulture), null,
                $"employee{i + 1}@example.test", $"9{(1000000 + i * 4231):0000000}", null, null, null,
                departments.GetValueOrDefault(department) is var d && d != default ? d : null, positions.GetValueOrDefault(position) is var p && p != default ? p : null, null, branch,
                hire, null, EmploymentType.FullTime, "Bank Muscat", (4000000 + i * 777).ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, nationality == "OM", null);
            if (Try(await Send<CreateEmployeeCommand, Result<Guid>>(new CreateEmployeeCommand(details)), "الموظفون") is not { } employee)
            {
                continue;
            }

            employees.Add(employee);
            Try(await Send<SetEmployeeSalaryCommand, Result>(new SetEmployeeSalaryCommand(employee, basic, decimal.Truncate(basic * 0.2m), 30m, 0m)), null);
        }

        // Leave: a few approved in the past, one waiting for a decision.
        var types = Ok(await Send<ListLeaveTypesQuery, Result<IReadOnlyList<LeaveTypeView>>>(new ListLeaveTypesQuery()), "leave types");
        var annual = types.FirstOrDefault(t => t.Kind == LeaveKind.Annual);
        var sick = types.FirstOrDefault(t => t.Kind == LeaveKind.Sick);
        if (annual is not null && sick is not null)
        {
            for (var i = 0; i < Math.Min(employees.Count, 6); i++)
            {
                var start = today.AddDays(-40 + i * 3);
                var kind = i % 3 == 2 ? sick : annual;
                if (Try(await Send<CreateLeaveRequestCommand, Result<Guid>>(new CreateLeaveRequestCommand(employees[i], kind.Id, start, start.AddDays(2), null)), "طلبات الإجازة") is { } request && i < 5)
                {
                    Try(await Send<ApproveLeaveRequestCommand, Result>(new ApproveLeaveRequestCommand(request, null)), null);
                }
            }
        }

        // Attendance for the last working days.
        for (var back = 1; back <= 10; back++)
        {
            var entries = employees.Select((e, i) => new AttendanceEntry(e, AttendanceStatus.Present, new TimeOnly(8, i % 4 == 0 ? 25 : 0), new TimeOnly(i % 3 == 0 ? 17 : 16, 0), null)).ToList();
            if (entries.Count > 0 && Try(await Send<SaveAttendanceDayCommand, Result<int>>(new SaveAttendanceDayCommand(today.AddDays(-back), entries)), null) is > 0)
            {
                Add("سجلات الحضور", entries.Count);
            }
        }

        // Last month's payroll, approved and paid from the first account.
        var previous = today.AddMonths(-1);
        if (employees.Count > 0 && accounts.Count > 0
            && Try(await Send<CreatePayrollRunCommand, Result<Guid>>(new CreatePayrollRunCommand(previous.Year, previous.Month, branch)), "مسيرات الرواتب") is { } run
            && Try(await Send<ApprovePayrollRunCommand, Result>(new ApprovePayrollRunCommand(run)), null))
        {
            Try(await Send<PayPayrollRunCommand, Result>(new PayPayrollRunCommand(run, accounts[0], today)), null);
        }
    }

    // ---- plumbing -----------------------------------------------------------------------------------------------------------------------

    private async Task<TResult> Send<TRequest, TResult>(TRequest request) => await Send<TRequest, TResult>(request, _ct);

    private async Task<TResult> Send<TRequest, TResult>(TRequest request, CancellationToken cancellationToken) =>
        await services.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request, cancellationToken);

    private T Add<T>(string kind, T value)
    {
        _added[kind] = _added.GetValueOrDefault(kind) + 1;
        return value;
    }

    private void Add(string kind, int count) => _added[kind] = _added.GetValueOrDefault(kind) + count;

    /// <summary>The step must work: the rest depends on it.</summary>
    private static T Ok<T>(Result<T> result, string what) =>
        result.IsSuccess ? result.Value : throw new InvalidOperationException($"sample data: could not {what}: {result.Error!.Code} {result.Error.Message} {string.Join("; ", result.Error.Details?.SelectMany(d => d.Value) ?? [])}");

    /// <summary>A step a rule may refuse (and that the person would simply not have done on the screen): counted as skipped, not as a failure.</summary>
    private T? Try<T>(Result<T> result, string? counts)
        where T : struct
    {
        if (result.IsSuccess)
        {
            if (counts is not null)
            {
                Add(counts, 1);
            }

            return result.Value;
        }

        _skipped++;
        return null;
    }

    private bool Try(Result result, string? counts)
    {
        if (result.IsSuccess)
        {
            if (counts is not null)
            {
                Add(counts, 1);
            }

            return true;
        }

        _skipped++;
        return false;
    }
}
