using System.Reflection;
using Bmp.Domain.Core;
using Bmp.Domain.Sales;

namespace Bmp.Architecture.Tests;

/// <summary>Business rules that are about the shape of the model rather than a run of it (traceability, R30).</summary>
public sealed class RuleShapeTests
{
    /// <summary>BRN-5: master data is Activity-level and has no branch of its own.</summary>
    [Theory]
    [InlineData(typeof(Customer))]
    [InlineData(typeof(Supplier))]
    [InlineData(typeof(Product))]
    [InlineData(typeof(Category))]
    [InlineData(typeof(Tax))]
    [InlineData(typeof(Unit))]
    public void Master_data_is_shared_across_branches(Type entity) =>
        entity.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ShouldNotContain("BranchId");

    /// <summary>RET-6: an issued credit note is immutable; there is no way to cancel, void, edit or delete it.</summary>
    [Fact]
    public void A_credit_note_has_no_way_to_be_changed_after_it_is_issued()
    {
        var forbidden = new[] { "Cancel", "Void", "Revise", "Update", "Delete", "Remove", "Edit" };
        var methods = typeof(CreditNote).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name);
        methods.Where(name => forbidden.Any(f => name.StartsWith(f, StringComparison.Ordinal))).ShouldBeEmpty();

        var handlers = Il.Types(Il.Application).Select(t => t.Name)
            .Where(n => n.Contains("CreditNote", StringComparison.Ordinal) && forbidden.Any(f => n.Contains(f, StringComparison.Ordinal)));
        handlers.ShouldBeEmpty();
    }

    /// <summary>STK-16: the cost method is kept on the product so FIFO or standard cost can be added without changing the movement model.</summary>
    [Fact]
    public void The_cost_method_is_kept_on_the_product_and_weighted_average_is_the_one_in_v1()
    {
        typeof(Product).GetProperty(nameof(Product.CostMethod))!.PropertyType.ShouldBe(typeof(CostMethod));
        Enum.GetNames<CostMethod>().ShouldContain("WeightedAverage");
    }
}
