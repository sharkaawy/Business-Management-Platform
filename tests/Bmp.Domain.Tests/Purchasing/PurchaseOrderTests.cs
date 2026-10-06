using Bmp.Domain.Common;
using Bmp.Domain.Purchasing;

namespace Bmp.Domain.Tests.Purchasing;

/// <summary>PUR-1, PUR-3, ROL-5: the purchase order lifecycle.</summary>
public sealed class PurchaseOrderTests
{
    private static readonly DateOnly Day = new(2026, 10, 6);
    private static readonly Guid Creator = Guid.NewGuid();
    private static readonly Guid Approver = Guid.NewGuid();

    /// <summary>Ids are assigned by EF when an entity is added; without a database the test assigns them.</summary>
    private static T WithIds<T>(T order, params object[] children)
        where T : Entity
    {
        foreach (var entity in children.Prepend(order))
        {
            typeof(Entity).GetProperty(nameof(Entity.Id))!.SetValue(entity, Guid.NewGuid());
        }

        return order;
    }

    private static PurchaseOrder NewOrder(params PurchaseOrderLineInput[] lines)
    {
        var order = NewOrderCore(lines);
        return WithIds(order, [.. order.Items]);
    }

    private static PurchaseOrder NewOrderCore(params PurchaseOrderLineInput[] lines) =>
        PurchaseOrder.Create("PO-000001", Guid.NewGuid(), Guid.NewGuid(), null, Day, null, null, lines.Length == 0 ? [Line(10m)] : lines).Value;

    private static PurchaseOrderLineInput Line(decimal quantity, decimal factor = 1m, decimal cost = 2m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), factor, quantity, cost);

    private static PurchaseOrder Approved(params PurchaseOrderLineInput[] lines)
    {
        var order = NewOrder(lines);
        order.Approve(Approver, Creator, allowSelfApproval: false, DateTime.UtcNow).IsSuccess.ShouldBeTrue();
        return order;
    }

    [Fact]
    public void A_new_order_is_a_draft_with_an_estimated_subtotal_and_base_quantities()
    {
        var order = NewOrder(Line(2m, factor: 12m, cost: 30.5m), Line(1m, cost: 0.333333m));

        order.Status.ShouldBe(PurchaseOrderStatus.Draft);
        order.Subtotal.ShouldBe(Money.Of(61.333m)); // 61.000 + 0.333
        var first = order.Items.First();
        (first.Quantity.Value, first.BaseQuantity.Value, first.LineAmount.Amount).ShouldBe((2m, 24m, 61m));
    }

    [Fact]
    public void Lines_are_validated()
    {
        PurchaseOrder.Create("PO-1", Guid.NewGuid(), Guid.NewGuid(), null, Day, null, null, []).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseOrder.Create("PO-1", Guid.NewGuid(), Guid.NewGuid(), null, Day, null, null, [Line(0m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseOrder.Create("PO-1", Guid.NewGuid(), Guid.NewGuid(), null, Day, null, null, [Line(1.0005m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseOrder.Create("PO-1", Guid.NewGuid(), Guid.NewGuid(), null, Day, null, null, [Line(1m, cost: -1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseOrder.Create("PO-1", Guid.NewGuid(), Guid.NewGuid(), null, Day, Day.AddDays(-1), null, [Line(1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public void Only_a_draft_can_be_revised()
    {
        var order = NewOrder();

        order.Revise(null, Day, null, "x", [Line(3m)]).IsSuccess.ShouldBeTrue();
        order.Items.Single().Quantity.Value.ShouldBe(3m);

        order.Approve(Approver, Creator, false, DateTime.UtcNow);
        order.Revise(null, Day, null, "y", [Line(1m)]).Error!.Code.ShouldBe("PUR-1");
    }

    [Fact]
    public void Approval_needs_a_different_user_unless_self_approval_is_allowed()
    {
        var order = NewOrder();

        order.Approve(Creator, Creator, allowSelfApproval: false, DateTime.UtcNow).Error!.Code.ShouldBe("ROL-5");
        order.Approve(Creator, Creator, allowSelfApproval: true, DateTime.UtcNow).IsSuccess.ShouldBeTrue();
        order.Approve(Approver, Creator, false, DateTime.UtcNow).Error!.Code.ShouldBe("PUR-1"); // already approved
    }

    [Fact]
    public void Receiving_moves_the_status_through_partially_received_to_received()
    {
        var order = Approved(Line(10m), Line(4m));
        var (a, b) = (order.Items.ElementAt(0).Id, order.Items.ElementAt(1).Id);

        order.Receive(a, Quantity.Of(10m)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(PurchaseOrderStatus.PartiallyReceived);

        order.Receive(b, Quantity.Of(1m)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(PurchaseOrderStatus.PartiallyReceived);

        order.Receive(b, Quantity.Of(3m)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(PurchaseOrderStatus.Received);
    }

    [Fact]
    public void Receiving_beyond_the_ordered_quantity_or_before_approval_is_refused()
    {
        var draft = NewOrder();
        draft.Receive(draft.Items.Single().Id, Quantity.Of(1m)).Error!.Code.ShouldBe("PUR-1");

        var order = Approved(Line(5m));
        var item = order.Items.Single().Id;
        order.Receive(item, Quantity.Of(5.001m)).Error!.Code.ShouldBe("PUR-3");
        order.Receive(item, Quantity.Zero).Error!.Type.ShouldBe(ErrorType.Validation);
        order.Receive(Guid.NewGuid(), Quantity.Of(1m)).Error!.Type.ShouldBe(ErrorType.NotFound);
        order.Items.Single().ReceivedQuantity.ShouldBe(Quantity.Zero);
    }

    [Fact]
    public void An_order_is_received_in_base_units_whatever_unit_it_was_written_in()
    {
        var order = Approved(Line(2m, factor: 12m)); // 2 boxes = 24 pieces

        order.Receive(order.Items.Single().Id, Quantity.Of(12m)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(PurchaseOrderStatus.PartiallyReceived);
        order.Receive(order.Items.Single().Id, Quantity.Of(12m)).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(PurchaseOrderStatus.Received);
    }

    [Fact]
    public void Cancel_works_before_anything_arrives_and_close_only_after()
    {
        var draft = NewOrder();
        draft.Cancel().IsSuccess.ShouldBeTrue();
        draft.Status.ShouldBe(PurchaseOrderStatus.Cancelled);
        draft.Close().Error!.Code.ShouldBe("PUR-1");

        var approved = Approved(Line(5m));
        approved.Close().Error!.Code.ShouldBe("PUR-1"); // nothing received yet
        approved.Receive(approved.Items.Single().Id, Quantity.Of(1m));
        approved.Cancel().Error!.Code.ShouldBe("PUR-1"); // goods already arrived
        approved.Close().IsSuccess.ShouldBeTrue();
        approved.Status.ShouldBe(PurchaseOrderStatus.Closed);
        approved.Receive(approved.Items.Single().Id, Quantity.Of(1m)).Error!.Code.ShouldBe("PUR-1");
    }
}
