using System.Text.RegularExpressions;
using Bmp.Application.Authorization;

namespace Bmp.Application.Tests.Authorization;

/// <summary>The code catalogue and docs/Permissions.md, docs/Modules.md never drift apart (ROL-2..4, PLN-4).</summary>
public sealed partial class CatalogTests
{
    [Fact]
    public void Permissions_match_the_document_exactly()
    {
        var documented = CatalogueRows()
            .Select(m => (Code: m.Groups["code"].Value, Module: m.Groups["module"].Value, Sensitive: m.Groups["s"].Value == "S"))
            .ToList();

        documented.Count.ShouldBe(81);
        Permissions.All.Select(p => (p.Code, Module: p.ModuleCode, Sensitive: p.IsSensitive))
            .ShouldBe(documented, ignoreOrder: true);
    }

    [Fact]
    public void Permission_codes_are_unique_and_follow_resource_dot_action()
    {
        Permissions.All.Select(p => p.Code).ShouldBeUnique();
        Permissions.All.ShouldAllBe(p => CodeFormat().IsMatch(p.Code));
    }

    [Fact]
    public void Every_permission_belongs_to_a_known_module()
    {
        var modules = ModuleCodes.All.Select(m => m.Code).ToHashSet();

        Permissions.All.ShouldAllBe(p => modules.Contains(p.ModuleCode));
    }

    [Fact]
    public void Module_dependencies_are_known_and_acyclic()
    {
        var byCode = ModuleCodes.All.ToDictionary(m => m.Code);
        byCode.Count.ShouldBe(18);

        foreach (var module in ModuleCodes.All)
        {
            module.DependsOn.ShouldAllBe(d => byCode.ContainsKey(d));
            Reaches(module.Code, module.Code, byCode, []).ShouldBeFalse($"{module.Code} depends on itself");
        }
    }

    [Fact]
    public void Core_modules_depend_on_nothing()
    {
        ModuleCodes.All.Where(m => m.IsCore).ShouldAllBe(m => m.DependsOn.Count == 0);
        ModuleCodes.All.Count(m => m.IsCore).ShouldBe(5); // PLN-5
    }

    private static bool Reaches(string from, string target, Dictionary<string, ModuleDefinition> modules, HashSet<string> seen)
    {
        foreach (var next in modules[from].DependsOn)
        {
            if (next == target || (seen.Add(next) && Reaches(next, target, modules, seen)))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<Match> CatalogueRows()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "Permissions.md"));
        var start = text.IndexOf("## 2. Catalogue", StringComparison.Ordinal);
        var end = text.IndexOf("**Total:**", start, StringComparison.Ordinal);
        return Row().Matches(text[start..end]);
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

    [GeneratedRegex(@"^\| `(?<code>[A-Za-z]+\.[A-Za-z]+)` \| (?<module>[A-Z_]+) \| (?<s>S?) *\|", RegexOptions.Multiline)]
    private static partial Regex Row();

    [GeneratedRegex(@"^[A-Z][A-Za-z]+\.[A-Z][A-Za-z]+$")]
    private static partial Regex CodeFormat();
}
