using Bmp.Domain.Platform;

namespace Bmp.Application.Authorization;

public static class LimitKeys
{
    public const string MaxUsers = "MAX_USERS";
    public const string MaxBranches = "MAX_BRANCHES";
    public const string MaxWarehouses = "MAX_WAREHOUSES";
    public const string MaxProducts = "MAX_PRODUCTS";
    public const string MaxInvoicesMonth = "MAX_INVOICES_MONTH";
    public const string MaxStorage = "MAX_STORAGE";

    public static IReadOnlyList<(string Key, LimitUnit Unit)> All { get; } =
    [
        (MaxUsers, LimitUnit.Count),
        (MaxBranches, LimitUnit.Count),
        (MaxWarehouses, LimitUnit.Count),
        (MaxProducts, LimitUnit.Count),
        (MaxInvoicesMonth, LimitUnit.Count),
        (MaxStorage, LimitUnit.Megabytes),
    ];
}

/// <summary>A plan seed row. <c>Limits</c> uses -1 for unlimited (PLN-7).</summary>
public sealed record PlanDefinition(
    string Code,
    string Name,
    bool IsTrial,
    int? TrialDays,
    BillingCycle? BillingCycle,
    IReadOnlyList<string> Modules,
    IReadOnlyDictionary<string, long> Limits);

/// <summary>docs/Modules.md §3: plans, plan × module and plan × limit. Prices are set by the Platform Admin (all seed at 0).</summary>
public static class PlanCatalog
{
    private static readonly string[] CoreModules = [ModuleCodes.Platform, ModuleCodes.Users, ModuleCodes.Branches, ModuleCodes.Settings, ModuleCodes.Audit];

    private static readonly string[] BasicModules =
    [
        .. CoreModules,
        ModuleCodes.Products, ModuleCodes.Customers, ModuleCodes.Taxes, ModuleCodes.Sales,
        ModuleCodes.Payments, ModuleCodes.Reports, ModuleCodes.Pos,
    ];

    private static readonly string[] StandardModules =
    [
        .. BasicModules,
        ModuleCodes.Suppliers, ModuleCodes.Purchases, ModuleCodes.Inventory, ModuleCodes.Expenses, ModuleCodes.Hr,
    ];

    private static readonly string[] ProModules = [.. StandardModules, ModuleCodes.SalesOrders, ModuleCodes.OnlinePayments];

    /// <summary>Trial gets every module except ONLINE_PAYMENTS (no live gateway during a trial).</summary>
    private static readonly string[] TrialModules = [.. StandardModules, ModuleCodes.SalesOrders];

    private static readonly Dictionary<string, long> TrialLimits = Limits(3, 1, 2, 100, 100, 200);
    private static readonly Dictionary<string, long> BasicLimits = Limits(3, 1, 1, 1_000, 500, 1_024);
    private static readonly Dictionary<string, long> StandardLimits = Limits(10, 3, 6, 10_000, 5_000, 10_240);
    private static readonly Dictionary<string, long> ProLimits = Limits(-1, -1, -1, -1, -1, 51_200);

    public static IReadOnlyList<PlanDefinition> All { get; } =
    [
        new("TRIAL", "Trial", true, 14, null, TrialModules, TrialLimits),
        .. Paid("BASIC", "Basic", BasicModules, BasicLimits),
        .. Paid("STANDARD", "Standard", StandardModules, StandardLimits),
        .. Paid("PRO", "Professional", ProModules, ProLimits),
    ];

    private static IEnumerable<PlanDefinition> Paid(string code, string name, string[] modules, Dictionary<string, long> limits)
    {
        yield return new PlanDefinition($"{code}_M", $"{name} (monthly)", false, null, BillingCycle.Monthly, modules, limits);
        yield return new PlanDefinition($"{code}_Y", $"{name} (yearly)", false, null, BillingCycle.Yearly, modules, limits);
    }

    private static Dictionary<string, long> Limits(long users, long branches, long warehouses, long products, long invoices, long storage) => new()
    {
        [LimitKeys.MaxUsers] = users,
        [LimitKeys.MaxBranches] = branches,
        [LimitKeys.MaxWarehouses] = warehouses,
        [LimitKeys.MaxProducts] = products,
        [LimitKeys.MaxInvoicesMonth] = invoices,
        [LimitKeys.MaxStorage] = storage,
    };
}

/// <summary>A country tax template seed (CFG-4). Oman first (TAX-1); other GCC states are added by the Platform Admin.</summary>
public sealed record TaxTemplateDefinition(string CountryCode, string Code, TaxType TaxType, decimal Rate, DateOnly EffectiveFrom)
{
    public string NameKey => $"TaxTemplates.{CountryCode}.{Code}";
}

public static class TaxCatalog
{
    /// <summary>Oman VAT came into force on 16 April 2021 at 5%. Zero-rated and Exempt are distinct (TAX-2).</summary>
    public static IReadOnlyList<TaxTemplateDefinition> All { get; } =
    [
        new("OM", "VAT_STANDARD", TaxType.Standard, 5m, new DateOnly(2021, 4, 16)),
        new("OM", "VAT_ZERO", TaxType.ZeroRated, 0m, new DateOnly(2021, 4, 16)),
        new("OM", "VAT_EXEMPT", TaxType.Exempt, 0m, new DateOnly(2021, 4, 16)),
    ];
}
