using Mono.Cecil;

namespace Bmp.Architecture.Tests;

/// <summary>
/// Dangerous APIs callable only from named classes (Architecture §14; risks R1, R6, R7, R10, R16).
/// To allow a new caller, add it here in the same commit and say why in the review.
/// </summary>
public sealed class AllowlistTests
{
    private static readonly HashSet<string> FilterBypassMethods =
    [
        "IgnoreQueryFilters",
        "FromSql", "FromSqlRaw", "FromSqlInterpolated",
        "ExecuteSql", "ExecuteSqlRaw", "ExecuteSqlInterpolated", "ExecuteSqlRawAsync", "ExecuteSqlInterpolatedAsync", "ExecuteSqlAsync",
        "SqlQuery", "SqlQueryRaw",
    ];

    /// <summary>AR-23: platform-admin services and the SQL hot spots of Architecture §7.</summary>
    private static readonly HashSet<string> FilterBypassAllowlist =
    [
        "Bmp.Infrastructure.Numbering.DocumentNumberService",
        "Bmp.Infrastructure.Inventory.StockPostingService", // D3: the guarded balance and valuation statements
        "Bmp.Infrastructure.Inventory.StockReconciliationService", // R7: read-only ledger sums, tenant named in every subquery
        "Bmp.Application.Sales.InvoiceMonthLimitCounter", // PLN-9: the whole Activity's invoices of the month, whatever the issuing member's branch scope; names the tenant itself
        "Bmp.Application.Subscriptions.SubscriptionJob", // the one cross-tenant read: which Activities have a due subscription
        "Bmp.Infrastructure.Identity.UserActivities", // which Activities one user belongs to, before any tenant is chosen
        "Bmp.Infrastructure.Payments.OnlineTransactionLookup", // OPY-3, OPY-6: which Activity owns a webhook reference; which open transactions are due (ids only)
    ];

    private static readonly HashSet<string> StockEntities = ["StockBalance", "StockMovement", "StockValuation"];

    /// <summary>D3: the only writer of stock.</summary>
    private static readonly HashSet<string> StockWriterAllowlist = ["Bmp.Infrastructure.Inventory.StockPostingService"];

    private static readonly HashSet<string> ClockAllowlist = ["Bmp.Infrastructure.Time.SystemClock"];

    /// <summary>D7: the shared rounding helper used by Money, Cost and Quantity.</summary>
    private static readonly HashSet<string> RoundingAllowlist = ["Bmp.Domain.Common.Rounding"];

    public static TheoryData<string> Assemblies() => [.. Il.All];

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Query_filter_bypass_and_raw_SQL_only_in_allowlist(string assembly)
    {
        // ISO-1, R1
        Offenders(assembly,
                c => c.DeclaringType.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                    && FilterBypassMethods.Contains(c.Name),
                FilterBypassAllowlist)
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Stock_entities_are_created_and_changed_only_by_StockPostingService(string assembly)
    {
        // D3, STK-1, R6, R7
        Offenders(assembly,
                c => Il.AssemblyOf(c.DeclaringType) == Il.Domain
                    && StockEntities.Contains(c.DeclaringType.Name)
                    && (c.Name == ".ctor" || c.Name.StartsWith("set_", StringComparison.Ordinal)),
                StockWriterAllowlist,
                allowSelf: true)
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void System_time_is_read_only_by_SystemClock(string assembly)
    {
        // D8, R16. BannedApiAnalyzers catches this at build time; this catches a suppressed warning.
        Offenders(assembly, IsSystemTimeRead, ClockAllowlist).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Decimal_rounding_only_in_Money(string assembly)
    {
        // D7, R10
        Offenders(assembly,
                c => c.Name == "Round"
                    && c.DeclaringType.FullName is "System.Math" or "System.Decimal"
                    && c.Parameters.Count > 0
                    && c.Parameters[0].ParameterType.FullName == "System.Decimal",
                RoundingAllowlist)
            .ShouldBeEmpty();
    }

    [Fact]
    public void Scanner_sees_the_allowed_clock_read()
    {
        // Proves the IL scan works: the one legitimate read must be found.
        Il.Calls(Il.Infrastructure)
            .Where(x => IsSystemTimeRead(x.Callee))
            .Select(x => x.Caller.FullName)
            .ShouldContain("Bmp.Infrastructure.Time.SystemClock");
    }

    [Fact]
    public void Scanner_sees_the_allowed_raw_SQL_and_rounding()
    {
        // Proves the other scans are not vacuous: the legitimate callers must be found.
        Il.Calls(Il.Infrastructure)
            .Where(x => IsFilterBypass(x.Callee))
            .Select(x => x.Caller.FullName)
            .ShouldContain("Bmp.Infrastructure.Numbering.DocumentNumberService");

        Il.Calls(Il.Domain)
            .Where(x => IsDecimalRound(x.Callee))
            .Select(x => x.Caller.FullName)
            .ShouldContain("Bmp.Domain.Common.Rounding");
    }

    [Fact]
    public void Allowlists_hold_no_stale_entries()
    {
        // An entry that no longer calls the guarded API is a hole waiting for a future caller.
        var bypassCallers = Il.All.SelectMany(Il.Calls).Where(x => IsFilterBypass(x.Callee)).Select(x => x.Caller.FullName).ToHashSet();
        var clockCallers = Il.All.SelectMany(Il.Calls).Where(x => IsSystemTimeRead(x.Callee)).Select(x => x.Caller.FullName).ToHashSet();

        FilterBypassAllowlist.Except(bypassCallers).ShouldBeEmpty();
        ClockAllowlist.Except(clockCallers).ShouldBeEmpty();
    }

    private static bool IsFilterBypass(MethodReference c) =>
        c.DeclaringType.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
        && FilterBypassMethods.Contains(c.Name);

    private static bool IsDecimalRound(MethodReference c) =>
        c.Name == "Round"
        && c.DeclaringType.FullName is "System.Math" or "System.Decimal"
        && c.Parameters.Count > 0
        && c.Parameters[0].ParameterType.FullName == "System.Decimal";

    private static bool IsSystemTimeRead(MethodReference c) =>
        c.DeclaringType.FullName is "System.DateTime" or "System.DateTimeOffset"
        && c.Name is "get_Now" or "get_UtcNow" or "get_Today";

    private static List<string> Offenders(
        string assembly, Func<MethodReference, bool> isGuarded, HashSet<string> allowlist, bool allowSelf = false) =>
        Il.Calls(assembly)
            .Where(x => isGuarded(x.Callee))
            .Where(x => !allowlist.Contains(x.Caller.FullName))
            .Where(x => !(allowSelf && x.Caller.FullName == x.Callee.DeclaringType.FullName))
            .Select(x => $"{x.Caller.FullName} -> {x.Callee.DeclaringType.Name}.{x.Callee.Name}")
            .Distinct()
            .ToList();
}
