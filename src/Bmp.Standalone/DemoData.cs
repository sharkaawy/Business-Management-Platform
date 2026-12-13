using System.Security.Claims;
using System.Text;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Inventory;
using Bmp.Application.Invitations;
using Bmp.Application.Purchasing;
using Bmp.Application.Roles;
using Bmp.Application.Sales;
using Bmp.Application.Subscriptions;
using Bmp.Application.Users;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Bmp.Standalone;

/// <summary>
/// The sample companies for a demonstration, each approved and with one account per role, products, customers, suppliers, stock, sales on
/// different dates (so the ageing and the dashboard have something to show), payments, purchases and expenses:
/// an electronics trader (Al Noor Trading) and a print shop (Shukr Printing: photocopying, digital, offset and large-format printing, binding).
/// Everything goes through the same handlers the screens use, so the rules apply to it as they do to real data.
/// Each company is prepared once: when its owner account already exists nothing of it is touched, so a database that already holds the first
/// company gets the next one the first time it starts with this version.
/// </summary>
internal static class DemoData
{
    public const string OwnerEmail = "owner@alnoor.demo";

    private enum Kind
    {
        Trader,
        PrintShop,
    }

    private sealed record Company(
        Kind Kind, string Domain, string OwnerName, string Name, string NameAr, string Registration, string Tax,
        (string Role, string Name, string NameAr, BranchScope Scope)[] Team)
    {
        public string Owner => "owner@" + Domain;

        public string EmailOf(string role) => role switch
        {
            SystemRoles.Manager => "manager@" + Domain,
            SystemRoles.Accountant => "accountant@" + Domain,
            SystemRoles.Sales => "sales@" + Domain,
            SystemRoles.Cashier => "cashier@" + Domain,
            _ => "storekeeper@" + Domain,
        };
    }

    private static readonly Company[] Companies =
    [
        new(Kind.Trader, "alnoor.demo", "Ahmed Al Shukaili", "Al Noor Trading", "شركة النور للتجارة", "DEMO-0001", "OM1100099001",
        [
            (SystemRoles.Manager, "Khalid Al Balushi", "خالد البلوشي", BranchScope.All),
            (SystemRoles.Accountant, "Mariam Al Said", "مريم السعيد", BranchScope.All),
            (SystemRoles.Sales, "Yousuf Al Rawahi", "يوسف الرواحي", BranchScope.Assigned),
            (SystemRoles.Cashier, "Fatma Al Kindi", "فاطمة الكندي", BranchScope.Assigned),
            (SystemRoles.Storekeeper, "Salim Al Hinai", "سالم الهنائي", BranchScope.Assigned),
        ]),
        new(Kind.PrintShop, "shukr.demo", "Said Al Shukri", "Shukr Printing", "شكر مطبوعات", "DEMO-0002", "OM1100099002",
        [
            (SystemRoles.Manager, "Hilal Al Siyabi", "هلال السيابي", BranchScope.All),
            (SystemRoles.Accountant, "Aisha Al Mahrouqi", "عائشة المحروقي", BranchScope.All),
            (SystemRoles.Sales, "Saif Al Busaidi", "سيف البوسعيدي", BranchScope.Assigned),
            (SystemRoles.Cashier, "Noura Al Zadjali", "نورة الزدجالي", BranchScope.Assigned),
            (SystemRoles.Storekeeper, "Rashid Al Riyami", "راشد الريامي", BranchScope.Assigned),
        ]),
    ];

    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, string dataDirectory)
    {
        if (!configuration.GetValue("Standalone:SeedDemoData", true))
        {
            return;
        }

        var password = configuration["Demo:Password"];
        if (string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("DemoData");
        var present = new List<Company>();
        foreach (var company in Companies)
        {
            try
            {
                using (var scope = services.CreateScope())
                {
                    if (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(company.Owner) is not null)
                    {
                        present.Add(company);
                        continue;
                    }
                }

                log.LogInformation("Preparing the demonstration company {Company} (once)...", company.Name);
                await new Seeder(services, password, company).RunAsync();
                present.Add(company);
                log.LogInformation("The demonstration company {Company} is ready.", company.Name);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "The demonstration data of {Company} could not be completed. The program works, but that sample company may be partial.", company.Name);
                Console.Error.WriteLine($"BMP: the demonstration data of {company.Name} could not be completed: " + ex.Message);
            }
        }

        WriteAccounts(dataDirectory, configuration, password, present);
    }

    private static void WriteAccounts(string dataDirectory, IConfiguration configuration, string password, IReadOnlyList<Company> companies)
    {
        var text = new StringBuilder();
        text.AppendLine("BMP demonstration accounts");
        text.AppendLine("==========================");
        text.AppendLine();
        text.AppendLine("All company accounts share one password, generated on this machine.");
        text.AppendLine();
        text.AppendLine($"Password: {password}");
        foreach (var company in companies)
        {
            text.AppendLine();
            text.AppendLine($"Company: {company.Name}  ({company.NameAr})");
            text.AppendLine($"  {company.Owner,-28} Owner        everything");
            foreach (var member in company.Team)
            {
                var email = company.EmailOf(member.Role);
                text.AppendLine($"  {email,-28} {member.Role,-12} {Describe(member.Role)}");
            }
        }

        text.AppendLine();
        text.AppendLine("Platform administrator (approves businesses, plans and modules; not part of any company):");
        text.AppendLine($"  {configuration["PlatformAdmin:Email"],-28} password: {configuration["PlatformAdmin:Password"]}");
        File.WriteAllText(Path.Combine(dataDirectory, "ACCOUNTS.txt"), text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Describe(string role) => role switch
    {
        SystemRoles.Manager => "daily operations, approvals",
        SystemRoles.Accountant => "finance, payments, tax, reports",
        SystemRoles.Sales => "customers, invoices, orders (assigned branch)",
        SystemRoles.Cashier => "point of sale, receipts (one branch)",
        _ => "stock only, no money figures",
    };

    private sealed class Seeder(IServiceProvider services, string password, Company company)
    {
        private readonly IClock _clock = services.GetRequiredService<IClock>();

        private DateOnly Today => DateOnly.FromDateTime(_clock.UtcNow.UtcDateTime);

        private readonly Guid _admin = Guid.NewGuid();
        private Guid _owner;
        private Guid _activity;

        private sealed record Setup(BranchView Branch, WarehouseView Warehouse, Dictionary<string, Guid> Members, IReadOnlyList<UnitView> Units, Guid Vat);

        public async Task RunAsync()
        {
            // ---- people and the business -------------------------------------------------------------------------------------
            _owner = await NewUser(company.Owner, company.OwnerName);
            _activity = Ok(await Run<RegisterActivityCommand, Result<Guid>>(_owner, new RegisterActivityCommand(company.Name, company.NameAr, company.Registration, company.Tax, "OM")), "register the business");
            Ok(await Run<ApproveActivityCommand, Result>(_admin, new ApproveActivityCommand(_activity), platformAdmin: true), "approve the business");
            // The Professional plan: every service (online payments included) and no limits, so the whole platform can be shown.
            Ok(await Run<ChangePlanCommand, Result>(_admin, new ChangePlanCommand(_activity, "PRO_Y", true), platformAdmin: true), "give the business the Professional plan");

            var branch = Ok(await Owner<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>(new ListBranchesQuery()), "branches").Single(b => b.IsMain);
            var roles = Ok(await Owner<ListRolesQuery, Result<IReadOnlyList<RoleView>>>(new ListRolesQuery()), "roles");
            var members = new Dictionary<string, Guid>();
            foreach (var (role, name, _, scope) in company.Team)
            {
                var email = company.EmailOf(role);
                var id = await NewUser(email, name);
                members[role] = id;
                var invitation = Ok(await Owner<InviteMemberCommand, Result<InvitationLink>>(
                    new InviteMemberCommand(email, [roles.Single(r => r.SystemRoleKey == role).Id], scope)), "invite " + role);
                var joined = Ok(await Run<AcceptInvitationCommand, Result<AcceptedInvitation>>(id, new AcceptInvitationCommand(invitation.Token), email: email), "accept " + role);
                if (scope == BranchScope.Assigned)
                {
                    Ok(await Owner<AssignMemberBranchesCommand, Result>(new AssignMemberBranchesCommand(joined.MembershipId, [branch.Id])), "assign the branch to " + role);
                }
            }

            var warehouse = Ok(await Owner<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(new ListWarehousesQuery()), "warehouses").Single();
            var units = Ok(await Owner<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(new ListUnitsQuery()), "units");
            var vat = Ok(await Owner<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(new ListTaxesQuery()), "taxes").Single(t => t.Code == "VAT-STD").Id;
            var setup = new Setup(branch, warehouse, members, units, vat);

            if (company.Kind == Kind.PrintShop)
            {
                await PrintShopAsync(setup);
            }
            else
            {
                await TraderAsync(setup);
            }
        }

        private async Task TraderAsync(Setup s)
        {
            var (branch, warehouse, members, units, vat) = (s.Branch, s.Warehouse, s.Members, s.Units, s.Vat);

            // ---- the catalogue --------------------------------------------------------------------------------------------------
            var piece = units.Single(u => u.Code == "PCS").Id;
            var hour = units.Single(u => u.Code == "HR").Id;

            var computers = Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, "COMP", "Computers", "الحواسيب")), "category");
            var accessories = Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, "ACC", "Accessories", "الإكسسوارات")), "category");
            var services_ = Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, "SRV", "Services", "الخدمات")), "category");

            async Task<Guid> Product(string sku, string name, string nameAr, Guid category, Guid unit, bool tracked, decimal price, decimal? reorder = null) =>
                Ok(await Owner<CreateProductCommand, Result<Guid>>(new CreateProductCommand(
                    new ProductInput(sku, name, nameAr, tracked ? ProductType.Goods : ProductType.Service, category, unit, vat, tracked, reorder), null, price, null)), "product " + sku);

            var laptop = await Product("LAP-001", "Business Laptop 15\"", "لابتوب أعمال 15 بوصة", computers, piece, true, 250m, 5m);
            var ultrabook = await Product("LAP-002", "Ultrabook 14\"", "لابتوب خفيف 14 بوصة", computers, piece, true, 420m, 3m);
            var mouse = await Product("MSE-010", "Wireless Mouse", "فأرة لاسلكية", accessories, piece, true, 6.5m, 20m);
            var keyboard = await Product("KBD-020", "Mechanical Keyboard", "لوحة مفاتيح ميكانيكية", accessories, piece, true, 18m, 10m);
            var monitor = await Product("MON-030", "24\" Monitor", "شاشة 24 بوصة", computers, piece, true, 95m, 5m);
            var cable = await Product("CBL-040", "USB-C Cable 1 m", "كابل USB-C بطول متر", accessories, piece, true, 2.2m, 50m);
            var install = await Product("SRV-100", "Installation Service", "خدمة تركيب", services_, hour, false, 15m);

            async Task<Guid> Customer(string code, string name, string nameAr, CustomerType type, string? tax, string phone, string city, int terms, decimal limit) =>
                Ok(await Owner<CreateCustomerCommand, Result<Guid>>(new CreateCustomerCommand(
                    new PartyInput(code, name, nameAr, tax, phone, null, null, city, null, terms), type, limit)), "customer " + code);

            var gulf = await Customer("C-001", "Gulf Electronics LLC", "الخليج للإلكترونيات", CustomerType.Business, "OM1100077001", "+968 9123 4567", "Muscat", 30, 5000m);
            var salim = await Customer("C-002", "Salim Al Harthy", "سالم الحارثي", CustomerType.Individual, null, "+968 9555 1212", "Sohar", 0, 0m);
            var schools = await Customer("C-003", "Muscat Schools Co", "مدارس مسقط", CustomerType.Business, "OM1100077003", "+968 2411 0099", "Muscat", 45, 3000m);

            async Task<Guid> Supplier(string code, string name, string nameAr, string tax, string phone, int terms) =>
                Ok(await Owner<CreateSupplierCommand, Result<Guid>>(new CreateSupplierCommand(
                    new PartyInput(code, name, nameAr, tax, phone, null, null, "Muscat", null, terms), "Bank Muscat 0123 4567 89")), "supplier " + code);

            var techSource = await Supplier("S-001", "Tech Source LLC", "مصدر التقنية", "OM1100088002", "+968 2456 7890", 45);
            var peripherals = await Supplier("S-002", "Gulf Peripherals", "الخليج للملحقات", "OM1100088004", "+968 2467 1100", 30);

            var cash = Ok(await Owner<CreateFinancialAccountCommand, Result<Guid>>(
                new CreateFinancialAccountCommand(FinancialAccountType.Cash, null, "CASH-MAIN", "Main Cash Box", "الصندوق الرئيسي", null, null, null, 500m)), "cash account");
            var bank = Ok(await Owner<CreateFinancialAccountCommand, Result<Guid>>(
                new CreateFinancialAccountCommand(FinancialAccountType.Bank, null, "BANK-01", "Bank Muscat Current", "بنك مسقط الجاري", "Bank Muscat", "0123456789", null, 12000m)), "bank account");

            // ---- stock the shop already holds, then what the suppliers sent ----------------------------------------------------
            StockLineInput Line(Guid product, decimal quantity, decimal cost) => new(product, null, piece, quantity, cost, null);
            Ok(await Owner<PostOpeningBalanceCommand, Result<Guid>>(new PostOpeningBalanceCommand(warehouse.Id,
                [Line(laptop, 12, 180m), Line(ultrabook, 6, 320m), Line(mouse, 80, 3m), Line(keyboard, 25, 11m), Line(monitor, 14, 62m), Line(cable, 200, 1m)])), "opening stock");

            // A purchase order still open (shows on the dashboard) and a supplier invoice received a month ago, partly paid.
            // The manager writes it and the owner approves it: nobody approves their own document (ROL-5).
            var order = Ok(await Run<CreatePurchaseOrderCommand, Result<Guid>>(members[SystemRoles.Manager], new CreatePurchaseOrderCommand(
                branch.Id, techSource, warehouse.Id, Today.AddDays(-3), Today.AddDays(7), "Restock laptops and mice",
                [new PurchaseLine(laptop, piece, 10, 175m), new PurchaseLine(mouse, piece, 40, 3m)]), _activity), "purchase order");
            Ok(await Owner<ApprovePurchaseOrderCommand, Result>(new ApprovePurchaseOrderCommand(order)), "approve the purchase order");

            var received = Ok(await Owner<CreatePurchaseInvoiceCommand, Result<Guid>>(new CreatePurchaseInvoiceCommand(
                branch.Id, peripherals, "GP-2026-0187", Today.AddDays(-30), Today.AddDays(-30), null, warehouse.Id, null, "Keyboards and cables",
                [new PurchaseInvoiceLine(keyboard, null, piece, 20, 10.5m, 0m, vat, null, null), new PurchaseInvoiceLine(cable, null, piece, 100, 0.9m, 0m, vat, null, null)])), "purchase invoice");
            Ok(await Owner<PostPurchaseInvoiceCommand, Result>(new PostPurchaseInvoiceCommand(received)), "post the purchase invoice");
            Ok(await Owner<DisbursePaymentCommand, Result<Guid>>(new DisbursePaymentCommand(
                peripherals, branch.Id, bank, PaymentMethodKind.Bank, 150m, Today.AddDays(-20), "TRF-0042", null, null, null, [new AllocationInput(received, 150m)])), "pay the supplier");

            // ---- sales on different dates -----------------------------------------------------------------------------------------
            SalesInvoiceLine Sell(Guid product, Guid unit, decimal quantity, decimal discount = 0m) => new(product, null, unit, quantity, null, discount, vat, null);

            var first = await Sell_(gulf, Today.AddDays(-38), "Office refresh", [Sell(laptop, piece, 3, 10m), Sell(mouse, piece, 10)]);
            Ok(await Owner<ReceivePaymentCommand, Result<Guid>>(new ReceivePaymentCommand(
                gulf, branch.Id, bank, PaymentMethodKind.Bank, 300m, Today.AddDays(-30), "TRF-7781", null, null, "Part payment", [new AllocationInput(first, 300m)])), "receive the part payment");

            var second = await Sell_(schools, Today.AddDays(-21), "Computer lab", [Sell(monitor, piece, 5), Sell(keyboard, piece, 5)]);
            var secondTotal = Ok(await Owner<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(new GetSalesInvoiceQuery(second)), "read the invoice").Total;
            Ok(await Owner<ReceivePaymentCommand, Result<Guid>>(new ReceivePaymentCommand(
                schools, branch.Id, bank, PaymentMethodKind.Bank, secondTotal, Today.AddDays(-14), "TRF-8120", null, null, null, [new AllocationInput(second, secondTotal)])), "receive the full payment");

            await Sell_(salim, Today.AddDays(-9), null, [Sell(ultrabook, piece, 1), Sell(install, hour, 2)]);
            await Sell_(gulf, Today.AddDays(-2), "Spare cables", [Sell(cable, piece, 40), Sell(mouse, piece, 5)]);

            // A draft left open, and one the cashier takes in cash today.
            Ok(await Owner<CreateSalesInvoiceCommand, Result<Guid>>(new CreateSalesInvoiceCommand(
                branch.Id, schools, Today, null, warehouse.Id, "Quote for the second lab", [Sell(monitor, piece, 8)])), "draft invoice");
            var counter = await Sell_(salim, Today, "Counter sale", [Sell(mouse, piece, 2), Sell(cable, piece, 3)]);
            var counterTotal = Ok(await Owner<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(new GetSalesInvoiceQuery(counter)), "read the counter invoice").Total;
            Ok(await Owner<ReceivePaymentCommand, Result<Guid>>(new ReceivePaymentCommand(
                salim, branch.Id, cash, PaymentMethodKind.Cash, counterTotal, Today, "POS", null, null, null, [new AllocationInput(counter, counterTotal)])), "cash receipt");

            // ---- running costs ---------------------------------------------------------------------------------------------------
            var rent = Ok(await Owner<CreateExpenseCategoryCommand, Result<Guid>>(new CreateExpenseCategoryCommand("RENT", "Rent", "إيجار")), "expense category");
            var utilities = Ok(await Owner<CreateExpenseCategoryCommand, Result<Guid>>(new CreateExpenseCategoryCommand("UTIL", "Electricity and water", "كهرباء ومياه")), "expense category");
            var fees = Ok(await Owner<CreateIncomeCategoryCommand, Result<Guid>>(new CreateIncomeCategoryCommand("FEES", "Service fees", "رسوم خدمات")), "income category");
            await Expense(branch.Id, rent, bank, Today.AddDays(-15), 450m, null, "Showroom rent");
            await Expense(branch.Id, utilities, cash, Today.AddDays(-6), 38.5m, vat, "Electricity bill");
            var income = Ok(await Owner<CreateIncomeCommand, Result<Guid>>(new CreateIncomeCommand(branch.Id, fees, null, cash, Today.AddDays(-4), 60m, vat, "Maintenance fees")), "income");
            Ok(await Owner<PostIncomeCommand, Result>(new PostIncomeCommand(income)), "post the income");

            // ---- a transfer and a loss, each approved by somebody other than who wrote it --------------------------------------
            var showroom = Ok(await Owner<CreateWarehouseCommand, Result<Guid>>(new CreateWarehouseCommand(branch.Id, "WH-SHOW", "Showroom Warehouse", "مستودع المعرض", null)), "showroom warehouse");
            var storekeeper = members[SystemRoles.Storekeeper];
            var manager = members[SystemRoles.Manager];
            var accountant = members[SystemRoles.Accountant];
            var transfer = Ok(await Run<CreateTransferCommand, Result<Guid>>(storekeeper, new CreateTransferCommand(
                warehouse.Id, showroom, Today.AddDays(-1), "Display stock", [new TransferLine(laptop, piece, 2, null, null)]), _activity), "transfer");
            Ok(await Run<ApproveTransferCommand, Result>(manager, new ApproveTransferCommand(transfer), _activity), "approve the transfer");
            Ok(await Run<PostTransferCommand, Result>(storekeeper, new PostTransferCommand(transfer), _activity), "post the transfer");

            var loss = Ok(await Run<CreateAdjustmentCommand, Result<Guid>>(storekeeper, new CreateAdjustmentCommand(
                warehouse.Id, AdjustmentReason.Damage, "Dropped during delivery", [new StockLineInput(mouse, null, piece, -3, null, null)]), _activity), "adjustment");
            Ok(await Run<SubmitAdjustmentCommand, Result>(storekeeper, new SubmitAdjustmentCommand(loss), _activity), "submit the adjustment");
            Ok(await Run<ApproveAdjustmentCommand, Result>(accountant, new ApproveAdjustmentCommand(loss), _activity), "approve the adjustment");

            async Task<Guid> Sell_(Guid customer, DateOnly date, string? notes, IReadOnlyList<SalesInvoiceLine> lines)
            {
                var id = Ok(await Owner<CreateSalesInvoiceCommand, Result<Guid>>(new CreateSalesInvoiceCommand(branch.Id, customer, date, null, warehouse.Id, notes, lines)), "sales invoice");
                Ok(await Owner<IssueSalesInvoiceCommand, Result>(new IssueSalesInvoiceCommand(id)), "issue the sales invoice");
                return id;
            }

            async Task Expense(Guid branchId, Guid category, Guid account, DateOnly date, decimal amount, Guid? tax, string text)
            {
                var id = Ok(await Owner<CreateExpenseCommand, Result<Guid>>(new CreateExpenseCommand(branchId, category, null, account, date, amount, tax, text)), "expense");
                Ok(await Owner<PostExpenseCommand, Result>(new PostExpenseCommand(id)), "post the expense");
            }
        }

        private readonly record struct Item(Guid Id, Guid Unit);

        /// <summary>
        /// A print shop: photocopying by the page, digital and offset printing, large-format printing by the square metre, binding and
        /// lamination, printing on shirts and mugs, and the paper, toner and rolls it all consumes.
        /// </summary>
        private async Task PrintShopAsync(Setup s)
        {
            var (branch, warehouse, members, vat) = (s.Branch, s.Warehouse, s.Members, s.Vat);
            Guid UnitOf(string code) => s.Units.Single(u => u.Code == code).Id;
            var pcs = UnitOf("PCS");
            var box = UnitOf("BOX");
            var hour = UnitOf("HR");
            var service = UnitOf("SRV");

            // ---- units the trade needs that the standard list does not have ------------------------------------------------------
            async Task<Guid> NewUnit(string code, string name, string nameAr, bool fraction) =>
                Ok(await Owner<CreateUnitCommand, Result<Guid>>(new CreateUnitCommand(code, name, nameAr, fraction)), "unit " + code);
            var page = await NewUnit("PG", "Page", "صفحة", false);
            var ream = await NewUnit("REAM", "Ream", "رزمة", false);
            var roll = await NewUnit("ROLL", "Roll", "رولة", false);
            var sqm = await NewUnit("SQM", "Square metre", "متر مربع", true);

            // ---- the catalogue --------------------------------------------------------------------------------------------------
            async Task<Guid> Category(string code, string name, string nameAr) =>
                Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, code, name, nameAr)), "category " + code);
            var copying = await Category("COPY", "Photocopying and scanning", "التصوير والمسح الضوئي");
            var digital = await Category("DIG", "Digital printing", "الطباعة الرقمية");
            var offset = await Category("OFF", "Offset printing", "الطباعة الأوفست");
            var large = await Category("LRG", "Large format printing", "الطباعة الكبيرة");
            var finishing = await Category("FIN", "Binding and finishing", "التجليد والتغليف");
            var special = await Category("SPC", "Special printing and design", "الطباعة الخاصة والتصميم");
            var materials = await Category("MAT", "Paper and materials", "الورق والخامات");
            var stationery = await Category("STA", "Stationery", "القرطاسية");

            async Task<Item> Make(string sku, string name, string nameAr, Guid category, Guid unit, bool goods, decimal price, decimal? reorder = null)
            {
                var id = Ok(await Owner<CreateProductCommand, Result<Guid>>(new CreateProductCommand(
                    new ProductInput(sku, name, nameAr, goods ? ProductType.Goods : ProductType.Service, category, unit, vat, goods, reorder), null, price, null)), "product " + sku);
                return new Item(id, unit);
            }

            // Photocopying and scanning, by the page.
            var copyBwA4 = await Make("CPY-BW-A4", "Photocopy black and white A4", "تصوير أبيض وأسود A4", copying, page, false, 0.020m);
            var copyBwA3 = await Make("CPY-BW-A3", "Photocopy black and white A3", "تصوير أبيض وأسود A3", copying, page, false, 0.050m);
            var copyClA4 = await Make("CPY-CL-A4", "Photocopy colour A4", "تصوير ملوّن A4", copying, page, false, 0.150m);
            var copyClA3 = await Make("CPY-CL-A3", "Photocopy colour A3", "تصوير ملوّن A3", copying, page, false, 0.350m);
            var scan = await Make("SCN-A4", "Scan to PDF (per page)", "مسح ضوئي إلى PDF (للصفحة)", copying, page, false, 0.100m);

            // Digital printing from a file.
            var digBwA4 = await Make("DIG-BW-A4", "Digital print black and white A4", "طباعة رقمية أبيض وأسود A4", digital, page, false, 0.040m);
            var digClA4 = await Make("DIG-CL-A4", "Digital print colour A4", "طباعة رقمية ملوّنة A4", digital, page, false, 0.200m);
            var digClA3 = await Make("DIG-CL-A3", "Digital print colour A3", "طباعة رقمية ملوّنة A3", digital, page, false, 0.450m);
            var cards = await Make("DIG-CARD", "Business cards, full colour both sides (box of 100)", "كروت شخصية ملوّنة وجهين (علبة 100)", digital, box, false, 4.500m);

            // Offset printing, by the piece, in quantity.
            var flyers = await Make("OFF-FLY-A5", "Flyer A5 offset, full colour", "فلاير A5 أوفست ملوّن", offset, pcs, false, 0.025m);
            var brochure = await Make("OFF-BRO-A4", "Tri-fold brochure A4 offset", "بروشور A4 ثلاث طيّات أوفست", offset, pcs, false, 0.080m);
            var letterhead = await Make("OFF-LTR", "Letterhead A4 offset", "ورق رسمي A4 أوفست", offset, pcs, false, 0.045m);
            var invoiceBook = await Make("OFF-INV", "Invoice book, duplicate carbonless (50 sets)", "دفتر فواتير نسختين كربون (50 طقم)", offset, pcs, false, 2.200m);
            var envelope = await Make("OFF-ENV", "Printed envelope DL", "ظرف مطبوع DL", offset, pcs, false, 0.060m);

            // Large format, by the square metre.
            var flex = await Make("LRG-FLEX", "Flex banner print", "طباعة بانر فلكس", large, sqm, false, 4.500m);
            var vinyl = await Make("LRG-VIN", "Vinyl sticker print and cut", "طباعة وقص استيكر فينيل", large, sqm, false, 8.000m);
            var foam = await Make("LRG-FOAM", "Foam board print", "طباعة على فوم بورد", large, sqm, false, 11.000m);
            var canvas = await Make("LRG-CANV", "Canvas print", "طباعة على كانفاس", large, sqm, false, 14.000m);
            var rollup = await Make("LRG-ROLL", "Roll-up banner 85 x 200 cm, complete", "رول أب 85 × 200 سم كامل", large, pcs, false, 19.000m);

            // Binding, lamination and finishing.
            var lamA4 = await Make("FIN-LAM-A4", "Lamination A4", "تغليف حراري A4", finishing, page, false, 0.300m);
            var lamA3 = await Make("FIN-LAM-A3", "Lamination A3", "تغليف حراري A3", finishing, page, false, 0.600m);
            var spiral = await Make("FIN-SPR", "Spiral binding", "تجليد سلك", finishing, pcs, false, 0.900m);
            var hardCover = await Make("FIN-HARD", "Hard cover binding (thesis)", "تجليد مقوّى (رسائل علمية)", finishing, pcs, false, 5.500m);
            var cutting = await Make("FIN-CUT", "Cutting and folding", "قص وطي", finishing, service, false, 1.000m);

            // Special printing and design.
            var shirt = await Make("SPC-TSH", "T-shirt print (DTF)", "طباعة تيشيرت (DTF)", special, pcs, false, 3.500m);
            var mug = await Make("SPC-MUG", "Mug print", "طباعة أكواب", special, pcs, false, 2.800m);
            var stamp = await Make("SPC-STMP", "Self-inking stamp", "ختم حبر ذاتي", special, pcs, false, 4.500m);
            var design = await Make("DSG-HR", "Graphic design", "تصميم جرافيك", special, hour, false, 8.000m);

            // What the shop buys, holds and sometimes sells as it is.
            var paperA4 = await Make("MAT-A4-80", "A4 paper 80 gsm (ream of 500)", "ورق A4 وزن 80 (رزمة 500)", materials, ream, true, 2.100m, 30m);
            var paperA3 = await Make("MAT-A3-80", "A3 paper 80 gsm (ream of 500)", "ورق A3 وزن 80 (رزمة 500)", materials, ream, true, 4.400m, 10m);
            var cardStock = await Make("MAT-CARD", "Coated card 300 gsm A4 (pack of 100)", "كرتون مصقول 300 جرام A4 (100 ورقة)", materials, box, true, 4.800m, 10m);
            var gloss = await Make("MAT-GLOSS", "Glossy photo paper 200 gsm A4 (pack of 50)", "ورق لامع 200 جرام A4 (50 ورقة)", materials, box, true, 3.900m, 25m);
            var tonerBlack = await Make("MAT-TNR-BK", "Toner black", "حبر تونر أسود", materials, pcs, true, 32.000m, 4m);
            var tonerColour = await Make("MAT-TNR-CL", "Toner colour set (CMY)", "طقم تونر ملوّن (CMY)", materials, pcs, true, 89.000m, 2m);
            var flexRoll = await Make("MAT-FLEX", "Flex roll 3.2 m x 50 m", "رول فلكس 3.2 × 50 م", materials, roll, true, 120.000m, 2m);
            var vinylRoll = await Make("MAT-VINYL", "Vinyl roll 1.27 m x 50 m", "رول فينيل 1.27 × 50 م", materials, roll, true, 80.000m, 2m);
            var folder = await Make("STA-FLD", "Plastic folder", "ملف بلاستيك", stationery, pcs, true, 0.250m, 100m);
            var notebook = await Make("STA-NBK", "Spiral notebook A5, printed cover", "دفتر سلك A5 بغلاف مطبوع", stationery, pcs, true, 0.900m, 50m);
            var pens = await Make("STA-PEN", "Ballpoint pens (box of 50)", "أقلام حبر (علبة 50)", stationery, box, true, 5.000m, 10m);

            // ---- customers and suppliers ----------------------------------------------------------------------------------------
            async Task<Guid> Customer(string code, string name, string nameAr, CustomerType type, string? tax, string phone, string city, int terms, decimal limit) =>
                Ok(await Owner<CreateCustomerCommand, Result<Guid>>(new CreateCustomerCommand(
                    new PartyInput(code, name, nameAr, tax, phone, null, null, city, null, terms), type, limit)), "customer " + code);

            var clinic = await Customer("C-101", "Muscat Medical Center", "مركز مسقط الطبي", CustomerType.Business, "OM1100077101", "+968 2456 1100", "Muscat", 30, 2000m);
            var school = await Customer("C-102", "Al Amal Private School", "مدرسة الأمل الخاصة", CustomerType.Business, "OM1100077102", "+968 2441 7788", "Seeb", 45, 3000m);
            var restaurant = await Customer("C-103", "Dar Al Salam Restaurant", "مطعم دار السلام", CustomerType.Business, "OM1100077103", "+968 9922 3344", "Muttrah", 15, 800m);
            var realEstate = await Customer("C-104", "Sohar Real Estate", "صحار للعقارات", CustomerType.Business, "OM1100077104", "+968 2685 4400", "Sohar", 30, 2500m);
            var student = await Customer("C-105", "Hamad Al Maqbali", "حمد المقبالي", CustomerType.Individual, null, "+968 9555 7070", "Muscat", 0, 0m);
            var walkIn = await Customer("C-106", "Walk-in customer", "عميل نقدي", CustomerType.Individual, null, "+968 9000 0000", "Muscat", 0, 0m);

            async Task<Guid> Supplier(string code, string name, string nameAr, string tax, string phone, int terms) =>
                Ok(await Owner<CreateSupplierCommand, Result<Guid>>(new CreateSupplierCommand(
                    new PartyInput(code, name, nameAr, tax, phone, null, null, "Muscat", null, terms), "Bank Muscat 0456 1234 77")), "supplier " + code);

            var paperTrade = await Supplier("S-101", "Gulf Paper Trading", "الخليج لتجارة الورق", "OM1100088101", "+968 2478 2200", 30);
            var printSupplies = await Supplier("S-102", "Print Supplies Oman", "مستلزمات الطباعة عُمان", "OM1100088102", "+968 2450 9090", 45);
            var tonerHouse = await Supplier("S-103", "Wafa Toner and Ink", "الوفاء للأحبار والتونر", "OM1100088103", "+968 2459 1234", 30);
            var flexCentre = await Supplier("S-104", "Flex and Vinyl Center", "مركز الفلكس والفينيل", "OM1100088104", "+968 2463 5566", 30);

            var cash = Ok(await Owner<CreateFinancialAccountCommand, Result<Guid>>(
                new CreateFinancialAccountCommand(FinancialAccountType.Cash, null, "CASH-MAIN", "Counter Cash Box", "صندوق المحل", null, null, null, 150m)), "cash account");
            var bank = Ok(await Owner<CreateFinancialAccountCommand, Result<Guid>>(
                new CreateFinancialAccountCommand(FinancialAccountType.Bank, null, "BANK-01", "Bank Muscat Current", "بنك مسقط الجاري", "Bank Muscat", "0456123477", null, 8000m)), "bank account");

            // ---- what the shop already holds ------------------------------------------------------------------------------------
            StockLineInput Stock(Item item, decimal quantity, decimal cost) => new(item.Id, null, item.Unit, quantity, cost, null);
            Ok(await Owner<PostOpeningBalanceCommand, Result<Guid>>(new PostOpeningBalanceCommand(warehouse.Id,
            [
                Stock(paperA4, 120, 1.450m), Stock(paperA3, 30, 3.100m), Stock(cardStock, 40, 3.200m), Stock(gloss, 60, 2.600m),
                Stock(tonerBlack, 10, 24m), Stock(tonerColour, 5, 68m), Stock(flexRoll, 4, 95m), Stock(vinylRoll, 6, 62m),
                Stock(folder, 600, 0.120m), Stock(notebook, 150, 0.450m), Stock(pens, 20, 3m),
            ])), "opening stock");

            // ---- purchases ------------------------------------------------------------------------------------------------------
            // A purchase order still open: the manager writes it and the owner approves it (nobody approves their own document, ROL-5).
            var order = Ok(await Run<CreatePurchaseOrderCommand, Result<Guid>>(members[SystemRoles.Manager], new CreatePurchaseOrderCommand(
                branch.Id, paperTrade, warehouse.Id, Today.AddDays(-3), Today.AddDays(5), "Paper for the month-end rush",
                [new PurchaseLine(paperA4.Id, ream, 80, 1.450m), new PurchaseLine(paperA3.Id, ream, 15, 3.100m)]), _activity), "purchase order");
            Ok(await Owner<ApprovePurchaseOrderCommand, Result>(new ApprovePurchaseOrderCommand(order)), "approve the purchase order");

            PurchaseInvoiceLine Bought(Item item, decimal quantity, decimal cost) => new(item.Id, null, item.Unit, quantity, cost, 0m, vat, null, null);
            var tonerBill = Ok(await Owner<CreatePurchaseInvoiceCommand, Result<Guid>>(new CreatePurchaseInvoiceCommand(
                branch.Id, tonerHouse, "WTI-2026-0412", Today.AddDays(-28), Today.AddDays(-28), null, warehouse.Id, null, "Toner for both printers",
                [Bought(tonerBlack, 4, 24m), Bought(tonerColour, 2, 68m)])), "toner invoice");
            Ok(await Owner<PostPurchaseInvoiceCommand, Result>(new PostPurchaseInvoiceCommand(tonerBill)), "post the toner invoice");
            Ok(await Owner<DisbursePaymentCommand, Result<Guid>>(new DisbursePaymentCommand(
                tonerHouse, branch.Id, bank, PaymentMethodKind.Bank, 100m, Today.AddDays(-20), "TRF-0311", null, null, null, [new AllocationInput(tonerBill, 100m)])), "pay for the toner");

            var rollsBill = Ok(await Owner<CreatePurchaseInvoiceCommand, Result<Guid>>(new CreatePurchaseInvoiceCommand(
                branch.Id, flexCentre, "FVC-8841", Today.AddDays(-12), Today.AddDays(-12), null, warehouse.Id, null, "Flex and vinyl rolls",
                [Bought(flexRoll, 2, 95m), Bought(vinylRoll, 2, 62m)])), "rolls invoice");
            Ok(await Owner<PostPurchaseInvoiceCommand, Result>(new PostPurchaseInvoiceCommand(rollsBill)), "post the rolls invoice");

            var paperBill = Ok(await Owner<CreatePurchaseInvoiceCommand, Result<Guid>>(new CreatePurchaseInvoiceCommand(
                branch.Id, printSupplies, "PSO-30177", Today.AddDays(-40), Today.AddDays(-40), null, warehouse.Id, null, "Card stock and photo paper",
                [Bought(cardStock, 20, 3.200m), Bought(gloss, 30, 2.600m)])), "paper invoice");
            Ok(await Owner<PostPurchaseInvoiceCommand, Result>(new PostPurchaseInvoiceCommand(paperBill)), "post the paper invoice");
            var paperBillTotal = Ok(await Owner<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(new GetPurchaseInvoiceQuery(paperBill)), "read the paper invoice").Total;
            Ok(await Owner<DisbursePaymentCommand, Result<Guid>>(new DisbursePaymentCommand(
                printSupplies, branch.Id, bank, PaymentMethodKind.Bank, paperBillTotal, Today.AddDays(-25), "TRF-0288", null, null, null, [new AllocationInput(paperBill, paperBillTotal)])), "pay for the paper");

            // ---- jobs, on different dates, paid in different ways ---------------------------------------------------------------
            SalesInvoiceLine Job(Item item, decimal quantity, decimal discount = 0m) => new(item.Id, null, item.Unit, quantity, null, discount, vat, null);
            Task<Guid> Invoice(Guid customer, int daysAgo, string? notes, params SalesInvoiceLine[] lines) => SellAsync(s, customer, Today.AddDays(-daysAgo), notes, lines);
            Task Collect(Guid customer, Guid invoice, Guid account, PaymentMethodKind method, int daysAgo, string reference, decimal? amount = null) =>
                CollectAsync(s, customer, invoice, account, method, Today.AddDays(-daysAgo), reference, amount);

            // Overdue: a brochure job for a customer with 30 days of credit, invoiced fifty days ago and not paid.
            await Invoice(realEstate, 50, "Project brochures", Job(brochure, 3000, 5m), Job(cutting, 2));

            // Exam papers and school print, part paid.
            var exams = await Invoice(school, 40, "Exam papers and school flyers", Job(digBwA4, 3000), Job(brochure, 1000), Job(spiral, 40));
            await Collect(school, exams, bank, PaymentMethodKind.Bank, 22, "TRF-5530", 200m);

            // Forms and stationery for the clinic, paid in full.
            var forms = await Invoice(clinic, 33, "Letterheads, forms and business cards", Job(letterhead, 2000), Job(invoiceBook, 10), Job(cards, 6), Job(envelope, 500));
            await Collect(clinic, forms, bank, PaymentMethodKind.Bank, 20, "TRF-5611");

            // A menu and a banner for the restaurant, part paid.
            var menu = await Invoice(restaurant, 26, "Menu printing and entrance banner", Job(digClA4, 300), Job(lamA4, 300), Job(flex, 6));
            await Collect(restaurant, menu, cash, PaymentMethodKind.Cash, 24, "RCPT-0042", 100m);

            // Exhibition stand for the real estate company: due soon, not paid yet.
            await Invoice(realEstate, 18, "Exhibition stand", Job(rollup, 4), Job(vinyl, 12), Job(foam, 4), Job(design, 3));

            // A thesis for a student, paid in cash on the day.
            var thesis = await Invoice(student, 9, "Thesis printing and binding", Job(digBwA4, 180), Job(digClA3, 6), Job(hardCover, 2), Job(lamA3, 6));
            await Collect(student, thesis, cash, PaymentMethodKind.Cash, 9, "POS");

            // Printed notebooks and shirts for the school, not paid yet.
            await Invoice(school, 3, "Sports day: shirts and notebooks", Job(shirt, 30), Job(notebook, 100), Job(mug, 12));

            // Paper and folders for the clinic, and a stamp.
            await Invoice(clinic, 1, "Paper, folders and a stamp", Job(paperA4, 10), Job(folder, 200), Job(stamp, 1));

            // A job still being priced: a draft.
            Ok(await Owner<CreateSalesInvoiceCommand, Result<Guid>>(new CreateSalesInvoiceCommand(
                branch.Id, restaurant, Today, null, warehouse.Id, "Quote: canvas pictures for the dining hall", [Job(canvas, 8), Job(design, 2)])), "draft invoice");

            // The counter: copies and scans paid in cash, every day for a week.
            for (var day = 6; day >= 0; day--)
            {
                var sale = await Invoice(walkIn, day, day == 0 ? "Counter sale" : null,
                    Job(copyBwA4, 60 + day * 15), Job(copyClA4, 10 + day * 2), Job(scan, 5 + day), Job(lamA4, 2 + day % 3));
                await Collect(walkIn, sale, cash, PaymentMethodKind.Cash, day, "POS");
            }

            var big = await Invoice(walkIn, 2, "A3 posters and copies", Job(copyClA3, 12), Job(copyBwA3, 40), Job(gloss, 2), Job(pens, 1));
            await Collect(walkIn, big, cash, PaymentMethodKind.Cash, 2, "POS");

            // ---- running costs --------------------------------------------------------------------------------------------------
            var rent = Ok(await Owner<CreateExpenseCategoryCommand, Result<Guid>>(new CreateExpenseCategoryCommand("RENT", "Rent", "إيجار")), "expense category");
            var utilities = Ok(await Owner<CreateExpenseCategoryCommand, Result<Guid>>(new CreateExpenseCategoryCommand("UTIL", "Electricity and water", "كهرباء ومياه")), "expense category");
            var maintenance = Ok(await Owner<CreateExpenseCategoryCommand, Result<Guid>>(new CreateExpenseCategoryCommand("MAINT", "Machine maintenance", "صيانة الماكينات")), "expense category");
            var salaries = Ok(await Owner<CreateExpenseCategoryCommand, Result<Guid>>(new CreateExpenseCategoryCommand("SAL", "Salaries", "رواتب")), "expense category");
            await SpendAsync(s, rent, bank, Today.AddDays(-15), 350m, null, "Shop and workshop rent");
            await SpendAsync(s, utilities, cash, Today.AddDays(-6), 85.5m, vat, "Electricity bill");
            await SpendAsync(s, maintenance, bank, Today.AddDays(-10), 120m, vat, "Printer service and drum replacement");
            await SpendAsync(s, salaries, bank, Today.AddDays(-5), 900m, null, "Staff salaries");

            // ---- the workshop, and paper lost to misprints, each approved by somebody other than who wrote it ------------------
            var workshop = Ok(await Owner<CreateWarehouseCommand, Result<Guid>>(new CreateWarehouseCommand(branch.Id, "WH-WORK", "Print Workshop", "ورشة الطباعة", null)), "workshop warehouse");
            var storekeeper = members[SystemRoles.Storekeeper];
            var transfer = Ok(await Run<CreateTransferCommand, Result<Guid>>(storekeeper, new CreateTransferCommand(
                warehouse.Id, workshop, Today.AddDays(-1), "Paper and toner for the presses",
                [new TransferLine(paperA4.Id, ream, 20, null, null), new TransferLine(paperA3.Id, ream, 5, null, null), new TransferLine(tonerBlack.Id, pcs, 2, null, null)]), _activity), "transfer");
            Ok(await Run<ApproveTransferCommand, Result>(members[SystemRoles.Manager], new ApproveTransferCommand(transfer), _activity), "approve the transfer");
            Ok(await Run<PostTransferCommand, Result>(storekeeper, new PostTransferCommand(transfer), _activity), "post the transfer");

            var waste = Ok(await Run<CreateAdjustmentCommand, Result<Guid>>(storekeeper, new CreateAdjustmentCommand(
                warehouse.Id, AdjustmentReason.Damage, "Misprints and paper jams", [new StockLineInput(paperA4.Id, null, ream, -3, null, null)]), _activity), "adjustment");
            Ok(await Run<SubmitAdjustmentCommand, Result>(storekeeper, new SubmitAdjustmentCommand(waste), _activity), "submit the adjustment");
            Ok(await Run<ApproveAdjustmentCommand, Result>(members[SystemRoles.Accountant], new ApproveAdjustmentCommand(waste), _activity), "approve the adjustment");
        }

        private async Task<Guid> SellAsync(Setup s, Guid customer, DateOnly date, string? notes, IReadOnlyList<SalesInvoiceLine> lines)
        {
            var id = Ok(await Owner<CreateSalesInvoiceCommand, Result<Guid>>(new CreateSalesInvoiceCommand(s.Branch.Id, customer, date, null, s.Warehouse.Id, notes, lines)), "sales invoice");
            Ok(await Owner<IssueSalesInvoiceCommand, Result>(new IssueSalesInvoiceCommand(id)), "issue the sales invoice");
            return id;
        }

        /// <summary>Takes a payment against one invoice: the whole of it, or the amount given.</summary>
        private async Task CollectAsync(Setup s, Guid customer, Guid invoice, Guid account, PaymentMethodKind method, DateOnly date, string reference, decimal? amount)
        {
            var paid = amount ?? Ok(await Owner<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(new GetSalesInvoiceQuery(invoice)), "read the invoice").Total;
            Ok(await Owner<ReceivePaymentCommand, Result<Guid>>(new ReceivePaymentCommand(
                customer, s.Branch.Id, account, method, paid, date, reference, null, null, null, [new AllocationInput(invoice, paid)])), "receive the payment");
        }

        private async Task SpendAsync(Setup s, Guid category, Guid account, DateOnly date, decimal amount, Guid? tax, string text)
        {
            var id = Ok(await Owner<CreateExpenseCommand, Result<Guid>>(new CreateExpenseCommand(s.Branch.Id, category, null, account, date, amount, tax, text)), "expense");
            Ok(await Owner<PostExpenseCommand, Result>(new PostExpenseCommand(id)), "post the expense");
        }

        // ---- plumbing ---------------------------------------------------------------------------------------------------------------

        private async Task<Guid> NewUser(string email, string name)
        {
            using var scope = services.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IAccountService>().RegisterAsync(new RegisterAccountRequest(email, password, name));
            return Ok(result, "create the account " + email);
        }

        private Task<TResult> Owner<TRequest, TResult>(TRequest request) => Run<TRequest, TResult>(_owner, request, _activity, email: company.Owner);

        /// <summary>Runs one handler as a signed-in person, the way a request would.</summary>
        private async Task<TResult> Run<TRequest, TResult>(Guid user, TRequest request, Guid? activity = null, bool platformAdmin = false, string? email = null)
        {
            using var scope = services.CreateScope();
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()), new(BmpClaims.EmailVerified, "true") };
            if (email is not null)
            {
                claims.Add(new Claim(ClaimTypes.Email, email));
            }

            if (activity is not null)
            {
                claims.Add(new Claim(BmpClaims.ActivityId, activity.ToString()!));
            }

            if (platformAdmin)
            {
                claims.Add(new Claim(ClaimTypes.Role, "PlatformAdmin"));
            }

            scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
                new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "demo")) };
            return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
        }

        private static T Ok<T>(Result<T> result, string what) => result.IsSuccess ? result.Value : throw Failed(result, what);

        private static void Ok(Result result, string what)
        {
            if (!result.IsSuccess)
            {
                throw Failed(result, what);
            }
        }

        private static InvalidOperationException Failed(Result result, string what) =>
            new($"demo data: could not {what}: {result.Error!.Code} {string.Join("; ", result.Error.Details?.Select(d => d.Key + "=" + string.Join(",", d.Value)) ?? [])}");
    }
}
