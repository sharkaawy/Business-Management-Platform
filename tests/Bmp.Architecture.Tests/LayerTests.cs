namespace Bmp.Architecture.Tests;

/// <summary>Dependency direction (Architecture §3, AR-4..AR-7; risks R18, R19).</summary>
public sealed class LayerTests
{
    [Fact]
    public void Domain_references_no_project_and_no_framework_beyond_the_BCL()
    {
        // AR-4
        Il.ReferencedAssemblies(Il.Domain)
            .Where(a => a.StartsWith("Bmp.", StringComparison.Ordinal)
                || a.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                || a.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                || a.StartsWith("Microsoft.Extensions", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [Fact]
    public void Application_references_only_Domain_among_projects_and_no_web_or_database_provider()
    {
        // AR-5
        Il.ReferencedAssemblies(Il.Application)
            .Where(a => (a.StartsWith("Bmp.", StringComparison.Ordinal) && a != Il.Domain)
                || a.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                || a.StartsWith("Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal)
                || a.StartsWith("Microsoft.EntityFrameworkCore.Relational", StringComparison.Ordinal)
                || a.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [Fact]
    public void Infrastructure_does_not_reference_hosts_or_contracts()
    {
        Il.ReferencedAssemblies(Il.Infrastructure)
            .Intersect([.. Il.Hosts, Il.Contracts])
            .ShouldBeEmpty();
    }

    [Fact]
    public void Contracts_reference_no_project()
    {
        // AR-3: MAUI can reference Contracts without pulling in Application.
        Il.ReferencedAssemblies(Il.Contracts)
            .Where(a => a.StartsWith("Bmp.", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Il.Web)]
    [InlineData(Il.Api)]
    [InlineData(Il.Jobs)]
    public void Hosts_use_Infrastructure_only_from_the_composition_root(string host)
    {
        // AR-6: pages, endpoints and components never touch Infrastructure types.
        var offenders = Il.Types(host)
            .Where(t => Il.Owner(t).Name != "Program")
            .Where(t => Il.ReferencedTypes(t).Any(r => Il.AssemblyOf(r) == Il.Infrastructure))
            .Select(t => t.FullName)
            .Distinct()
            .ToList();

        offenders.ShouldBeEmpty();
    }
}
