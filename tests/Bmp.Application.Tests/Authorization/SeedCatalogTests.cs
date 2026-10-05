using System.Text.RegularExpressions;
using Bmp.Application.Authorization;
using Bmp.Domain.Platform;

namespace Bmp.Application.Tests.Authorization;

/// <summary>The seeded system roles, plans and limits never drift from docs/Permissions.md and docs/Modules.md.</summary>
public sealed partial class SeedCatalogTests
{
    private static readonly string Check = char.ConvertFromUtf32(0x2713);

    private static readonly string[] RoleColumns = ["Manager", "Accountant", "Sales", "Cashier", "Storekeeper"];

    [Fact]
    public void System_roles_match_the_role_matrix_in_the_document()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "Permissions.md"));
        var matrix = text[text.IndexOf("## 3. System role matrix", StringComparison.Ordinal)..text.IndexOf("### 3.1", StringComparison.Ordinal)];

        var documented = RoleColumns.ToDictionary(r => r, _ => new List<string>());
        foreach (Match row in MatrixRow().Matches(matrix))
        {
            var cells = row.Groups["cells"].Value.Split('|');
            for (var i = 0; i < RoleColumns.Length; i++)
            {
                if (cells[i].Contains(Check, StringComparison.Ordinal))
                {
                    documented[RoleColumns[i]].Add(row.Groups["code"].Value);
                }
            }
        }

        foreach (var role in RoleColumns)
        {
            SystemRoles.All.Single(r => r.Key == role).Permissions.Order().ShouldBe(documented[role].Order(), role);
        }
    }

    [Fact]
    public void Owner_holds_every_permission_and_no_role_holds_an_unknown_one()
    {
        var all = Permissions.All.Select(p => p.Code).ToHashSet();

        SystemRoles.All.Single(r => r.Key == SystemRoles.Owner).Permissions.ToHashSet().ShouldBe(all, ignoreOrder: true);
        SystemRoles.All.SelectMany(r => r.Permissions).Where(c => !all.Contains(c)).ShouldBeEmpty();
        SystemRoles.All.ShouldAllBe(r => r.Permissions.Distinct().Count() == r.Permissions.Count);
    }

    [Fact]
    public void Role_defaults_follow_the_document()
    {
        // Permissions Â§3.1
        SystemRoles.All.Select(r => (r.Key, r.DefaultBranchScope, r.MaxDiscountPercent)).ShouldBe(
        [
            ("Owner", BranchScope.All, (decimal?)null),
            ("Manager", BranchScope.All, 20m),
            ("Accountant", BranchScope.All, 0m),
            ("Sales", BranchScope.Assigned, 10m),
            ("Cashier", BranchScope.Assigned, 5m),
            ("Storekeeper", BranchScope.Assigned, 0m),
        ]);
    }

    [Fact]
    public void Sensitive_permissions_are_never_in_a_system_role_except_where_the_document_grants_them()
    {
        // ROL-4: the document keeps owner-level items (Settings.Manage, Audit.View, Data.Export, Roles.Manage,
        // Inventory.AllowNegative, OnlinePayments.ManageGateway) with the Owner only.
        string[] ownerOnly =
        [
            Permissions.Settings.Manage, Permissions.Audit.View, Permissions.Data.Export,
            Permissions.Roles.Manage, Permissions.Inventory.AllowNegative, Permissions.OnlinePayments.ManageGateway,
        ];

        SystemRoles.All.Where(r => r.Key != SystemRoles.Owner)
            .SelectMany(r => r.Permissions.Intersect(ownerOnly).Select(p => $"{r.Key}:{p}"))
            .ShouldBeEmpty();
    }

    [Fact]
    public void Plan_limits_match_the_table_in_the_document()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "Modules.md"));
        var section = text[text.IndexOf("### 3.2 Plan", StringComparison.Ordinal)..text.IndexOf("**Counting", StringComparison.Ordinal)];
        string[] plans = ["TRIAL", "BASIC_M", "STANDARD_M", "PRO_M"];

        var rows = LimitRow().Matches(section);
        rows.Count.ShouldBe(LimitKeys.All.Count);
        foreach (Match row in rows)
        {
            var values = row.Groups["values"].Value.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(v => long.Parse(v.Replace(",", string.Empty, StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture))
                .ToArray();

            for (var i = 0; i < plans.Length; i++)
            {
                PlanCatalog.All.Single(p => p.Code == plans[i]).Limits[row.Groups["key"].Value].ShouldBe(values[i], $"{plans[i]} {row.Groups["key"].Value}");
            }
        }
    }

    [Fact]
    public void Monthly_and_yearly_rows_share_modules_and_limits()
    {
        foreach (var family in new[] { "BASIC", "STANDARD", "PRO" })
        {
            var monthly = PlanCatalog.All.Single(p => p.Code == $"{family}_M");
            var yearly = PlanCatalog.All.Single(p => p.Code == $"{family}_Y");

            monthly.Modules.ShouldBe(yearly.Modules);
            monthly.Limits.ShouldBe(yearly.Limits);
            monthly.BillingCycle.ShouldBe(BillingCycle.Monthly);
            yearly.BillingCycle.ShouldBe(BillingCycle.Yearly);
        }
    }

    [Fact]
    public void Every_plan_has_the_core_modules_and_all_its_dependencies()
    {
        // PLN-4, PLN-5
        var core = ModuleCodes.All.Where(m => m.IsCore).Select(m => m.Code).ToList();

        foreach (var plan in PlanCatalog.All)
        {
            plan.Modules.ShouldBeSubsetOf(ModuleCodes.All.Select(m => m.Code));
            plan.Modules.Distinct().Count().ShouldBe(plan.Modules.Count, plan.Code);
            core.ShouldBeSubsetOf(plan.Modules);
            foreach (var module in plan.Modules)
            {
                ModuleCodes.All.Single(m => m.Code == module).DependsOn.ShouldBeSubsetOf(plan.Modules, $"{plan.Code}/{module}");
            }

            plan.Limits.Keys.Order().ShouldBe(LimitKeys.All.Select(l => l.Key).Order(), plan.Code);
        }
    }

    [Fact]
    public void Trial_is_14_days_without_online_payments_and_only_Pro_has_them()
    {
        var trial = PlanCatalog.All.Single(p => p.IsTrial);

        PlanCatalog.All.Count(p => p.IsTrial).ShouldBe(1);
        trial.TrialDays.ShouldBe(14);
        trial.Modules.ShouldNotContain(ModuleCodes.OnlinePayments);
        PlanCatalog.All.Where(p => p.Modules.Contains(ModuleCodes.OnlinePayments)).Select(p => p.Code).ShouldBe(["PRO_M", "PRO_Y"]);
    }

    [Fact]
    public void Oman_has_standard_zero_rated_and_exempt_templates()
    {
        // TAX-1, TAX-2
        TaxCatalog.All.Select(t => (t.Code, t.TaxType, t.Rate)).ShouldBe(
        [
            ("VAT_STANDARD", TaxType.Standard, 5m),
            ("VAT_ZERO", TaxType.ZeroRated, 0m),
            ("VAT_EXEMPT", TaxType.Exempt, 0m),
        ]);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BusinessManagementPlatform.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [GeneratedRegex(@"^\| `(?<code>[A-Za-z]+\.[A-Za-z]+)` \|(?<cells>.*)\|\s*$", RegexOptions.Multiline)]
    private static partial Regex MatrixRow();

    [GeneratedRegex(@"^\| `(?<key>MAX_[A-Z_]+)` \|[^|]+\|(?<values>.*)\|\s*$", RegexOptions.Multiline)]
    private static partial Regex LimitRow();
}
