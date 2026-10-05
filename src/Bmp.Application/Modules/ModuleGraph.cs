using Bmp.Application.Authorization;

namespace Bmp.Application.Modules;

/// <summary>
/// PLN-4, PLN-5 as pure functions over the module catalogue, so the admin screen, the plan-change service and the
/// handlers share one definition of "what does enabling or disabling this module imply".
/// </summary>
public static class ModuleGraph
{
    private static readonly Dictionary<string, ModuleDefinition> Catalogue = ModuleCodes.All.ToDictionary(m => m.Code);

    public static bool Exists(string code) => Catalogue.ContainsKey(code);

    public static bool IsCore(string code) => Catalogue.TryGetValue(code, out var m) && m.IsCore;

    /// <summary>Every module <paramref name="code"/> needs, directly or indirectly (not including itself).</summary>
    public static IReadOnlySet<string> RequiredBy(string code)
    {
        var result = new HashSet<string>();
        var pending = new Stack<string>([code]);
        while (pending.Count > 0)
        {
            foreach (var dependency in Catalogue[pending.Pop()].DependsOn)
            {
                if (result.Add(dependency))
                {
                    pending.Push(dependency);
                }
            }
        }

        return result;
    }

    /// <summary>M-1: the dependencies of <paramref name="code"/> that are not enabled yet, in catalogue order.</summary>
    public static IReadOnlyList<string> MissingFor(string code, IReadOnlySet<string> enabled) =>
        [.. ModuleCodes.All.Select(m => m.Code).Where(c => RequiredBy(code).Contains(c) && !enabled.Contains(c))];

    /// <summary>M-2: the enabled modules that need <paramref name="code"/>, directly or indirectly.</summary>
    public static IReadOnlyList<string> EnabledDependantsOf(string code, IReadOnlySet<string> enabled) =>
        [.. ModuleCodes.All.Select(m => m.Code).Where(c => enabled.Contains(c) && RequiredBy(c).Contains(code))];
}
