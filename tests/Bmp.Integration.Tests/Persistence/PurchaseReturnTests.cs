using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>PUR-4, TAX-9, STK-8, STK-10: purchase returns against posted invoices.</summary>
public sealed class PurchaseReturnTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 6);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_return_takes_the_stock_out_credits_the_invoice_and_uses_the_original_lines_tax()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 10m, 3.333m);
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);

        var id = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 4m, null)])).Value;
        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s, id)).Value;
        view.Number.ShouldStartWith("PR-");
        (view.Status, view.Subtotal, view.TaxTotal, view.Total, view.CreditApplied, view.CreditUnapplied).ShouldBe((PurchaseReturnStatus.Posted, 13.332m, 0.667m, 13.999m, 13.999m, 0m));
        (view.Lines.Single().TaxType, view.Lines.Single().TaxRate).ShouldBe(("Standard", 5m));

        (await Balance(s)).ShouldBe(6m);
        await using var db = fixture.Create(s.Activity).Db;
        var movement = await db.Set<StockMovement>().SingleAsync(m => m.ReferenceType == StockReferenceType.PurchaseReturn);
        (movement.MovementType, movement.Quantity.Value, movement.UnitCost.Value).ShouldBe((StockMovementType.PurchaseReturn, 4m, 3.333m)); // out at the average (STK-8)
        var inv = await db.Set<PurchaseInvoice>().SingleAsync(i => i.Id == invoice);
        (inv.CreditedAmount.Amount, inv.ReturnedTotal.Amount, inv.ReturnCount).ShouldBe((13.999m, 13.999m, 1));
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Returns_add_up_exactly_to_the_original_line_and_never_beyond_it()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 10m, 3.333m);
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);
        var original = (await _host.Run<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(s.Owner, new GetPurchaseInvoiceQuery(invoice), s.Activity)).Value.Lines.Single(l => l.ProductId is not null);

        decimal net = 0, tax = 0;
        foreach (var quantity in new[] { 3m, 3m, 4m })
        {
            var id = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, quantity, null)])).Value;
            (await Post(s, id)).IsSuccess.ShouldBeTrue();
            var view = (await Get(s, id)).Value;
            net += view.Subtotal;
            tax += view.TaxTotal;
        }

        (net, tax).ShouldBe((original.NetAmount, original.TaxAmount)); // nothing lost to rounding, nothing given back twice
        (await Balance(s)).ShouldBe(0m);

        var extra = await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 0.001m, null)]);
        (await Post(s, extra.Value)).Error!.Code.ShouldBe("PUR-4");
        (await Returnable(s, invoice)).Single(l => l.IsStocked).ReturnableQuantity.ShouldBe(0m);
    }

    [Fact]
    public async Task A_return_larger_than_what_is_left_is_refused_and_leaves_the_draft_as_it_was()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 10m, 1m);
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);
        var first = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 7m, null)])).Value;
        await Post(s, first);

        var tooMuch = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 4m, null)])).Value;

        (await Post(s, tooMuch)).Error!.Code.ShouldBe("PUR-4");
        (await Get(s, tooMuch)).Value.Status.ShouldBe(PurchaseReturnStatus.Draft);
        (await Balance(s)).ShouldBe(3m);
    }

    [Fact]
    public async Task Not_enough_stock_stops_the_whole_return_and_the_invoice_keeps_its_returnable_quantity()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 10m, 1m);
        await TakeStockOut(s, 8m); // sold or lost since: only 2 left
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);
        var id = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 5m, null)])).Value;

        (await Post(s, id)).Error!.Code.ShouldBe("STK-10");

        (await Get(s, id)).Value.Status.ShouldBe(PurchaseReturnStatus.Draft);
        (await Returnable(s, invoice)).Single(l => l.IsStocked).ReturnableQuantity.ShouldBe(10m);
        (await Balance(s)).ShouldBe(2m);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<PurchaseInvoice>().SingleAsync(i => i.Id == invoice)).CreditedAmount.Amount.ShouldBe(0m);
    }

    [Fact]
    public async Task Parallel_returns_of_the_last_goods_let_exactly_one_through()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 5m, 1m);
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);
        var drafts = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            drafts.Add((await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 5m, null)])).Value);
        }

        var results = await Task.WhenAll(drafts.Select(d => Post(s, d)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "PUR-4" || r.Error.Type == ErrorType.Concurrency);
        (await Balance(s)).ShouldBe(0m);
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_service_line_can_be_credited_without_touching_stock()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 10m, 1m);
        var freight = (await Returnable(s, invoice)).Single(l => !l.IsStocked);

        var id = (await Create(s, invoice, [new PurchaseReturnLine(freight.ItemId, 1m, null)])).Value;
        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        (await Get(s, id)).Value.Total.ShouldBe(4.2m); // freight 4.000 + 5% tax
        (await Balance(s)).ShouldBe(10m);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().CountAsync(m => m.ReferenceType == StockReferenceType.PurchaseReturn)).ShouldBe(0);
    }

    [Fact]
    public async Task A_draft_can_be_changed_or_deleted_and_a_posted_return_cannot()
    {
        var s = await Setup();
        var invoice = await PostedInvoice(s, 10m, 1m);
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);
        var id = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 2m, null)])).Value;

        (await Revise(s, id, [new PurchaseReturnLine(line.ItemId, 3m, null)])).IsSuccess.ShouldBeTrue();
        (await Get(s, id)).Value.Lines.Single().Quantity.ShouldBe(3m);
        var gone = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 1m, null)])).Value;
        (await _host.Run<DeletePurchaseReturnCommand, Result>(s.Buyer, new DeletePurchaseReturnCommand(gone), s.Activity)).IsSuccess.ShouldBeTrue();

        await Post(s, id);
        (await Revise(s, id, [new PurchaseReturnLine(line.ItemId, 1m, null)])).Error!.Code.ShouldBe("PUR-2");
        (await Post(s, id)).Error!.Code.ShouldBe("PUR-2");
        (await _host.Run<DeletePurchaseReturnCommand, Result>(s.Buyer, new DeletePurchaseReturnCommand(id), s.Activity)).Error!.Code.ShouldBe("PUR-2");
    }

    [Fact]
    public async Task Only_a_posted_invoices_own_lines_can_be_returned()
    {
        var s = await Setup();
        var posted = await PostedInvoice(s, 10m, 1m);
        var other = await PostedInvoice(s, 5m, 1m, number: "SI-OTHER");
        var draft = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            s.Buyer, new CreatePurchaseInvoiceCommand(s.Branch, s.Supplier, "SI-DRAFT", Today, Today, null, s.Warehouse, null, null, [Stocked(s, 1m, 1m)]), s.Activity)).Value;
        var line = (await Returnable(s, posted)).Single(l => l.IsStocked);

        (await Create(s, draft, [new PurchaseReturnLine(line.ItemId, 1m, null)])).Error!.Code.ShouldBe("PUR-4");
        (await Create(s, other, [new PurchaseReturnLine(line.ItemId, 1m, null)])).Error!.Code.ShouldBe("PUR-4"); // a line of another invoice
        (await Create(s, posted, [])).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Create(s, posted, [new PurchaseReturnLine(line.ItemId, 0m, null)])).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task Roles_and_Activities_limit_who_returns_goods()
    {
        var s = await Setup();
        var other = await Setup();
        var invoice = await PostedInvoice(s, 10m, 1m);
        var line = (await Returnable(s, invoice)).Single(l => l.IsStocked);
        var id = (await Create(s, invoice, [new PurchaseReturnLine(line.ItemId, 1m, null)])).Value;

        (await _host.Run<CreatePurchaseReturnCommand, Result<Guid>>(
            s.Viewer, new CreatePurchaseReturnCommand(invoice, null, null, null, [new PurchaseReturnLine(line.ItemId, 1m, null)]), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<PostPurchaseReturnCommand, Result>(s.Viewer, new PostPurchaseReturnCommand(id), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<GetPurchaseReturnQuery, Result<PurchaseReturnView>>(other.Owner, new GetPurchaseReturnQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Buyer, Guid Viewer, Guid Branch, Guid Warehouse, Guid Supplier, Guid Product, Guid Vat, Guid Pcs);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Return Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var buyer = await AddMember(activity, SystemRoles.Manager);
        var viewer = await AddMember(activity, SystemRoles.Storekeeper);
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var vat = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value.Single(t => t.Code == "VAT-STD").Id;
        var pcs = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(owner, new ListUnitsQuery(), activity)).Value.Single(u => u.Code == "PCS").Id;
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, null, null), activity)).Value;
        return new Scene(activity, owner, buyer, viewer, warehouse.BranchId, warehouse.Id, supplier, product, vat, pcs);
    }

    private static PurchaseInvoiceLine Stocked(Scene s, decimal quantity, decimal cost) =>
        new(s.Product, null, s.Pcs, quantity, cost, 0m, s.Vat, null, null);

    /// <summary>A posted invoice with one stocked line and 4.000 of freight, both at 5% VAT.</summary>
    private async Task<Guid> PostedInvoice(Scene s, decimal quantity, decimal cost, string number = "SI-1")
    {
        var id = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            s.Buyer, new CreatePurchaseInvoiceCommand(s.Branch, s.Supplier, number, Today, Today, null, s.Warehouse, null, null,
                [Stocked(s, quantity, cost), new PurchaseInvoiceLine(null, "Freight", null, 1m, 4m, 0m, s.Vat, null, null)]), s.Activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(s.Buyer, new PostPurchaseInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<IReadOnlyList<ReturnableLine>> Returnable(Scene s, Guid invoice) =>
        (await _host.Run<GetReturnableLinesQuery, Result<IReadOnlyList<ReturnableLine>>>(s.Owner, new GetReturnableLinesQuery(invoice), s.Activity)).Value;

    private Task<Result<Guid>> Create(Scene s, Guid invoice, IReadOnlyList<PurchaseReturnLine> lines) =>
        _host.Run<CreatePurchaseReturnCommand, Result<Guid>>(s.Buyer, new CreatePurchaseReturnCommand(invoice, null, null, "test", lines), s.Activity);

    private Task<Result> Revise(Scene s, Guid id, IReadOnlyList<PurchaseReturnLine> lines) =>
        _host.Run<RevisePurchaseReturnCommand, Result>(s.Buyer, new RevisePurchaseReturnCommand(id, s.Warehouse, Today, null, lines), s.Activity);

    private Task<Result> Post(Scene s, Guid id) => _host.Run<PostPurchaseReturnCommand, Result>(s.Buyer, new PostPurchaseReturnCommand(id), s.Activity);

    private Task<Result<PurchaseReturnView>> Get(Scene s, Guid id) =>
        _host.Run<GetPurchaseReturnQuery, Result<PurchaseReturnView>>(s.Owner, new GetPurchaseReturnQuery(id), s.Activity);

    /// <summary>Stock leaves by a sale, so there is less than the invoice brought in.</summary>
    private async Task TakeStockOut(Scene s, decimal quantity)
    {
        var adjustment = (await _host.Run<CreateAdjustmentCommand, Result<Guid>>(
            s.Owner, new CreateAdjustmentCommand(s.Warehouse, AdjustmentReason.Loss, "test", [new StockLineInput(s.Product, null, s.Pcs, -quantity, null, null)]), s.Activity)).Value;
        await _host.Run<SubmitAdjustmentCommand, Result>(s.Owner, new SubmitAdjustmentCommand(adjustment), s.Activity);
        await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, true, StockCountMode.Recompute, null, 0, null, null)), s.Activity);
        (await _host.Run<ApproveAdjustmentCommand, Result>(s.Owner, new ApproveAdjustmentCommand(adjustment), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task<decimal> Balance(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync()).Sum(b => b.Quantity.Value);
    }

    private async Task<IReadOnlyList<StockDrift>> Drift(Scene s) =>
        (await _host.Run<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>(s.Owner, new ReconcileStockQuery(), s.Activity)).Value;

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
