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
/// The sample company for a demonstration: an approved electronics trader with one account per role, products, customers, suppliers,
/// stock, sales on different dates (so the ageing and the dashboard have something to show), payments, purchases and expenses.
/// Everything goes through the same handlers the screens use, so the rules apply to it as they do to real data.
/// It runs once: when the owner account already exists nothing is touched.
/// </summary>
internal static class DemoData
{
    public const string OwnerEmail = "owner@alnoor.demo";

    private static readonly (string Role, string Email, string Name, string NameAr, BranchScope Scope)[] Team =
    [
        (SystemRoles.Manager, "manager@alnoor.demo", "Khalid Al Balushi", "خالد البلوشي", BranchScope.All),
        (SystemRoles.Accountant, "accountant@alnoor.demo", "Mariam Al Said", "مريم السعيد", BranchScope.All),
        (SystemRoles.Sales, "sales@alnoor.demo", "Yousuf Al Rawahi", "يوسف الرواحي", BranchScope.Assigned),
        (SystemRoles.Cashier, "cashier@alnoor.demo", "Fatma Al Kindi", "فاطمة الكندي", BranchScope.Assigned),
        (SystemRoles.Storekeeper, "storekeeper@alnoor.demo", "Salim Al Hinai", "سالم الهنائي", BranchScope.Assigned),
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
        try
        {
            using (var scope = services.CreateScope())
            {
                if (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(OwnerEmail) is not null)
                {
                    WriteAccounts(dataDirectory, configuration, password);
                    return;
                }
            }

            log.LogInformation("Preparing the demonstration company (once)...");
            await new Seeder(services, password).RunAsync();
            WriteAccounts(dataDirectory, configuration, password);
            log.LogInformation("The demonstration company is ready.");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "The demonstration data could not be completed. The program works, but the sample company may be partial.");
            Console.Error.WriteLine("BMP: the demonstration data could not be completed: " + ex.Message);
        }
    }

    private static void WriteAccounts(string dataDirectory, IConfiguration configuration, string password)
    {
        var text = new StringBuilder();
        text.AppendLine("BMP demonstration accounts");
        text.AppendLine("==========================");
        text.AppendLine();
        text.AppendLine("Company: Al Noor Trading  (شركة النور للتجارة)");
        text.AppendLine("All company accounts share one password, generated on this machine.");
        text.AppendLine();
        text.AppendLine($"Password: {password}");
        text.AppendLine();
        text.AppendLine($"  {OwnerEmail,-28} Owner        everything");
        foreach (var member in Team)
        {
            text.AppendLine($"  {member.Email,-28} {member.Role,-12} {Describe(member.Role)}");
        }

        text.AppendLine();
        text.AppendLine("Platform administrator (approves businesses, plans and modules; not part of the company):");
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

    private sealed class Seeder(IServiceProvider services, string password)
    {
        private readonly IClock _clock = services.GetRequiredService<IClock>();

        private DateOnly Today => DateOnly.FromDateTime(_clock.UtcNow.UtcDateTime);

        private readonly Guid _admin = Guid.NewGuid();
        private Guid _owner;
        private Guid _activity;

        public async Task RunAsync()
        {
            // ---- people and the business -------------------------------------------------------------------------------------
            _owner = await NewUser(OwnerEmail, "Ahmed Al Shukaili");
            _activity = Ok(await Run<RegisterActivityCommand, Result<Guid>>(_owner, new RegisterActivityCommand("Al Noor Trading", "شركة النور للتجارة", "DEMO-0001", "OM1100099001", "OM")), "register the business");
            Ok(await Run<ApproveActivityCommand, Result>(_admin, new ApproveActivityCommand(_activity), platformAdmin: true), "approve the business");
            // The Professional plan: every service (online payments included) and no limits, so the whole platform can be shown.
            Ok(await Run<ChangePlanCommand, Result>(_admin, new ChangePlanCommand(_activity, "PRO_Y", true), platformAdmin: true), "give the business the Professional plan");

            var branch = Ok(await Owner<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>(new ListBranchesQuery()), "branches").Single(b => b.IsMain);
            var roles = Ok(await Owner<ListRolesQuery, Result<IReadOnlyList<RoleView>>>(new ListRolesQuery()), "roles");
            var members = new Dictionary<string, Guid>();
            foreach (var (role, email, name, _, scope) in Team)
            {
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

            // ---- the catalogue --------------------------------------------------------------------------------------------------
            var warehouse = Ok(await Owner<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(new ListWarehousesQuery()), "warehouses").Single();
            var units = Ok(await Owner<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(new ListUnitsQuery()), "units");
            var piece = units.Single(u => u.Code == "PCS").Id;
            var hour = units.Single(u => u.Code == "HR").Id;
            var vat = Ok(await Owner<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(new ListTaxesQuery()), "taxes").Single(t => t.Code == "VAT-STD").Id;

            var computers = Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, "COMP", "Computers", "الحواسيب")), "category");
            var accessories = Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, "ACC", "Accessories", "الإكسسوارات")), "category");
            var services_ = Ok(await Owner<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand(null, "SRV", "Services", "الخدمات")), "category");

            Guid Product(string sku, string name, string nameAr, Guid category, Guid unit, bool tracked, decimal price, decimal? reorder = null) =>
                Ok(Owner<CreateProductCommand, Result<Guid>>(new CreateProductCommand(
                    new ProductInput(sku, name, nameAr, tracked ? ProductType.Goods : ProductType.Service, category, unit, vat, tracked, reorder), null, price, null)).GetAwaiter().GetResult(), "product " + sku);

            var laptop = Product("LAP-001", "Business Laptop 15\"", "لابتوب أعمال 15 بوصة", computers, piece, true, 250m, 5m);
            var ultrabook = Product("LAP-002", "Ultrabook 14\"", "لابتوب خفيف 14 بوصة", computers, piece, true, 420m, 3m);
            var mouse = Product("MSE-010", "Wireless Mouse", "فأرة لاسلكية", accessories, piece, true, 6.5m, 20m);
            var keyboard = Product("KBD-020", "Mechanical Keyboard", "لوحة مفاتيح ميكانيكية", accessories, piece, true, 18m, 10m);
            var monitor = Product("MON-030", "24\" Monitor", "شاشة 24 بوصة", computers, piece, true, 95m, 5m);
            var cable = Product("CBL-040", "USB-C Cable 1 m", "كابل USB-C بطول متر", accessories, piece, true, 2.2m, 50m);
            var install = Product("SRV-100", "Installation Service", "خدمة تركيب", services_, hour, false, 15m);

            Guid Customer(string code, string name, string nameAr, CustomerType type, string? tax, string phone, string city, int terms, decimal limit) =>
                Ok(Owner<CreateCustomerCommand, Result<Guid>>(new CreateCustomerCommand(
                    new PartyInput(code, name, nameAr, tax, phone, null, null, city, null, terms), type, limit)).GetAwaiter().GetResult(), "customer " + code);

            var gulf = Customer("C-001", "Gulf Electronics LLC", "الخليج للإلكترونيات", CustomerType.Business, "OM1100077001", "+968 9123 4567", "Muscat", 30, 5000m);
            var salim = Customer("C-002", "Salim Al Harthy", "سالم الحارثي", CustomerType.Individual, null, "+968 9555 1212", "Sohar", 0, 0m);
            var schools = Customer("C-003", "Muscat Schools Co", "مدارس مسقط", CustomerType.Business, "OM1100077003", "+968 2411 0099", "Muscat", 45, 3000m);

            Guid Supplier(string code, string name, string nameAr, string tax, string phone, int terms) =>
                Ok(Owner<CreateSupplierCommand, Result<Guid>>(new CreateSupplierCommand(
                    new PartyInput(code, name, nameAr, tax, phone, null, null, "Muscat", null, terms), "Bank Muscat 0123 4567 89")).GetAwaiter().GetResult(), "supplier " + code);

            var techSource = Supplier("S-001", "Tech Source LLC", "مصدر التقنية", "OM1100088002", "+968 2456 7890", 45);
            var peripherals = Supplier("S-002", "Gulf Peripherals", "الخليج للملحقات", "OM1100088004", "+968 2467 1100", 30);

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

        // ---- plumbing ---------------------------------------------------------------------------------------------------------------

        private async Task<Guid> NewUser(string email, string name)
        {
            using var scope = services.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IAccountService>().RegisterAsync(new RegisterAccountRequest(email, password, name));
            return Ok(result, "create the account " + email);
        }

        private Task<TResult> Owner<TRequest, TResult>(TRequest request) => Run<TRequest, TResult>(_owner, request, _activity, email: OwnerEmail);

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
