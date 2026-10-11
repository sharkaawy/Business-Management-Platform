using System.Text.RegularExpressions;

namespace Bmp.Architecture.Tests;

/// <summary>
/// R30 / Plan phase 12: every business rule has a test. <c>docs/Rules.csv</c> is the map from rule ID to test names; this
/// gate fails on an unmapped rule, on a test name that no longer exists, and on a rule the document has and the map lacks.
/// A rule may also be <c>Deferred</c> to a backlog item or <c>NotApplicable</c> (a v1 decision with no behaviour), and
/// both say so in the file.
/// </summary>
public sealed partial class TraceabilityTests
{
    private static readonly string Root = FindRoot();

    private sealed record Row(string Id, string Tests, string Status);

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "Rules.csv")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("docs/Rules.csv was not found above " + AppContext.BaseDirectory);
    }

    private static List<Row> Rows() =>
        [.. File.ReadAllLines(Path.Combine(Root, "docs", "Rules.csv")).Skip(1).Where(l => l.Length > 0).Select(l =>
        {
            var p = l.Split(',', 5);
            return new Row(p[0], p[3], p[4]);
        })];

    [Fact]
    public void No_rule_is_unmapped()
    {
        Rows().Where(r => r.Status == "Unmapped").Select(r => r.Id).ShouldBeEmpty();
    }

    [Fact]
    public void A_covered_rule_names_tests_and_every_name_exists()
    {
        // Test sources, one text per file: a name "Class.Method" must find the method in a file that declares the class.
        var sources = Directory.EnumerateFiles(Path.Combine(Root, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText).ToList();

        var problems = new List<string>();
        foreach (var row in Rows().Where(r => r.Status == "Covered"))
        {
            var names = row.Tests.Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (names.Length == 0)
            {
                problems.Add($"{row.Id}: covered but names no test");
                continue;
            }

            foreach (var name in names)
            {
                var parts = name.Split('.');
                var type = parts[0];
                var method = parts.Length > 1 ? parts[1] : null;
                var found = sources.Any(s => s.Contains($"class {type}", StringComparison.Ordinal) &&
                    (method is null || Regex.IsMatch(s, $@"\b{Regex.Escape(method)}\s*\(")));
                if (!found)
                {
                    problems.Add($"{row.Id}: {name} does not exist");
                }
            }
        }

        problems.Count.ShouldBe(0, string.Join(" | ", problems.Take(30)));
    }

    [Fact]
    public void Deferred_rules_point_at_a_backlog_item_and_the_others_have_a_known_status()
    {
        var backlog = File.ReadAllText(Path.Combine(Root, "docs", "Backlog.md"));
        foreach (var row in Rows())
        {
            if (row.Status.StartsWith("Deferred ", StringComparison.Ordinal))
            {
                backlog.ShouldContain($"| {row.Status["Deferred ".Length..]} |", customMessage: $"{row.Id} is deferred to a backlog item that is not in docs/Backlog.md");
            }
            else
            {
                new[] { "Covered", "NotApplicable" }.ShouldContain(row.Status, $"{row.Id} has the status '{row.Status}'");
            }
        }
    }

    [Fact]
    public void The_map_and_the_rule_document_list_the_same_rules()
    {
        var document = File.ReadAllText(Path.Combine(Root, "docs", "Business Rules v1.0.md"));
        var inDocument = RuleRow().Matches(document).Select(m => m.Groups[1].Value).ToHashSet();
        var inMap = Rows().Select(r => r.Id).ToHashSet();

        inDocument.Except(inMap).ShouldBeEmpty("rules in the document but not in Rules.csv");
        inMap.Except(inDocument).ShouldBeEmpty("rules in Rules.csv but not in the document");
    }

    [GeneratedRegex(@"^\| ([A-Z]{2,4}-\d+) \|", RegexOptions.Multiline)]
    private static partial Regex RuleRow();
}
