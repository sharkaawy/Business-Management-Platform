using Bmp.Application.Authorization;
using Bmp.Application.Modules;

namespace Bmp.Application.Tests.Modules;

/// <summary>PLN-4, PLN-5 over the catalogue in docs/Modules.md.</summary>
public sealed class ModuleGraphTests
{
    [Fact]
    public void Dependencies_are_resolved_transitively()
    {
        ModuleGraph.RequiredBy(ModuleCodes.OnlinePayments).Order().ShouldBe(
            new[] { ModuleCodes.Payments, ModuleCodes.Sales, ModuleCodes.Customers, ModuleCodes.Products, ModuleCodes.Taxes }.Order());
        ModuleGraph.RequiredBy(ModuleCodes.Products).ShouldBeEmpty();
    }

    [Fact]
    public void The_catalogue_has_no_cycles_and_no_unknown_dependencies()
    {
        var all = ModuleCodes.All.Select(m => m.Code).ToHashSet();

        foreach (var module in ModuleCodes.All)
        {
            module.DependsOn.ShouldBeSubsetOf(all);
            ModuleGraph.RequiredBy(module.Code).ShouldNotContain(module.Code);
        }
    }

    [Fact]
    public void Missing_dependencies_exclude_those_already_enabled()
    {
        IReadOnlySet<string> enabled = new HashSet<string> { ModuleCodes.Products, ModuleCodes.Customers };

        ModuleGraph.MissingFor(ModuleCodes.Sales, enabled).ShouldBe([ModuleCodes.Taxes]);
        ModuleGraph.MissingFor(ModuleCodes.Products, enabled).ShouldBeEmpty();
    }

    [Fact]
    public void Enabled_dependants_include_indirect_ones()
    {
        IReadOnlySet<string> enabled = new HashSet<string>
        {
            ModuleCodes.Products, ModuleCodes.Customers, ModuleCodes.Taxes, ModuleCodes.Sales, ModuleCodes.SalesOrders,
        };

        ModuleGraph.EnabledDependantsOf(ModuleCodes.Customers, enabled).ShouldBe([ModuleCodes.Sales, ModuleCodes.SalesOrders]);
        ModuleGraph.EnabledDependantsOf(ModuleCodes.SalesOrders, enabled).ShouldBeEmpty();
    }

    [Fact]
    public void Core_modules_are_the_five_from_PLN_5()
    {
        ModuleCodes.All.Where(m => ModuleGraph.IsCore(m.Code)).Select(m => m.Code).Order().ShouldBe(
            new[] { ModuleCodes.Platform, ModuleCodes.Users, ModuleCodes.Branches, ModuleCodes.Settings, ModuleCodes.Audit }.Order());
        ModuleGraph.Exists("NOPE").ShouldBeFalse();
    }
}
