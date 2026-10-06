using Bmp.Application.Activities;
using Bmp.Application.Branches;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// R12 / GEN-10: master data is deactivated, never deleted (GEN-5), and a deactivated record keeps its code: reuse is
/// refused, in the handler with a Conflict and in the database by the unique index. Nullable keys (SKU, barcode,
/// category code) are filtered so any number of rows without one coexist.
/// </summary>
public sealed class UniquenessTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task DeactivateThenReuseCode_Rejected_for_every_master_with_a_code()
    {
        var (activity, owner) = await NewActivity();
        await Override(activity, LimitKeys.MaxBranches, 5);
        await Override(activity, LimitKeys.MaxWarehouses, 5);
        var main = await MainBranch(activity);

        // Each case: create, deactivate, create again with the same code (different case on purpose).
        var cases = new (string Name, Func<string, Task<Result<Guid>>> Create, Func<Guid, Task<Result>> Deactivate)[]
        {
            ("Branch", code => Run<CreateBranchCommand, Result<Guid>>(activity, owner, new CreateBranchCommand(code, "B", null, null, null, null)),
                id => Run<DeactivateBranchCommand, Result>(activity, owner, new DeactivateBranchCommand(id))),
            ("Warehouse", code => Run<CreateWarehouseCommand, Result<Guid>>(activity, owner, new CreateWarehouseCommand(main, code, "W", null, null)),
                id => Run<DeactivateWarehouseCommand, Result>(activity, owner, new DeactivateWarehouseCommand(id))),
            ("Unit", code => Run<CreateUnitCommand, Result<Guid>>(activity, owner, new CreateUnitCommand(code, "U", null, false)),
                id => Run<SetUnitStatusCommand, Result>(activity, owner, new SetUnitStatusCommand(id, false))),
            ("Category", code => Run<CreateCategoryCommand, Result<Guid>>(activity, owner, new CreateCategoryCommand(null, code, "C", null)),
                id => Run<SetCategoryStatusCommand, Result>(activity, owner, new SetCategoryStatusCommand(id, false))),
            ("Tax", code => Run<CreateTaxCommand, Result<Guid>>(activity, owner, new CreateTaxCommand(code, "T", null, TaxType.Standard, 5m, new DateOnly(2025, 1, 1))),
                id => Run<SetTaxStatusCommand, Result>(activity, owner, new SetTaxStatusCommand(id, false))),
            ("TaxExemptionReason", code => Run<CreateExemptionReasonCommand, Result<Guid>>(activity, owner, new CreateExemptionReasonCommand(code, "R", null)),
                id => Run<SetExemptionReasonStatusCommand, Result>(activity, owner, new SetExemptionReasonStatusCommand(id, false))),
            ("Customer", code => Run<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(Party(code), CustomerType.Business, null)),
                id => Run<SetCustomerStatusCommand, Result>(activity, owner, new SetCustomerStatusCommand(id, false))),
            ("Supplier", code => Run<CreateSupplierCommand, Result<Guid>>(activity, owner, new CreateSupplierCommand(Party(code), null)),
                id => Run<SetSupplierStatusCommand, Result>(activity, owner, new SetSupplierStatusCommand(id, false))),
        };

        foreach (var (name, create, deactivate) in cases)
        {
            var id = (await create("reuse1")).Value;
            (await deactivate(id)).IsSuccess.ShouldBeTrue(name);

            var again = await create("REUSE1");
            again.IsFailure.ShouldBeTrue($"{name}: a deactivated record's code must not be reusable");
            again.Error!.Type.ShouldBe(ErrorType.Conflict, name);
        }
    }

    [Fact]
    public async Task The_database_itself_rejects_a_duplicate_code_even_when_the_handler_is_bypassed()
    {
        var (activity, _) = await NewActivity();
        await using (var db = fixture.Create(activity).Db)
        {
            db.Add(Unit.Create("DUP", "First", null, false));
            await db.SaveChangesAsync();
        }

        await using var second = fixture.Create(activity).Db;
        second.Add(Unit.Create("dup", "Second", null, false));
        await Should.ThrowAsync<DbUpdateException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Rows_without_a_value_never_clash_but_a_value_is_unique()
    {
        var (activity, owner) = await NewActivity();
        var pcs = (await Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(activity, owner, new ListUnitsQuery())).Value.Single(u => u.Code == "PCS").Id;

        // SKU and barcode (nullable, filtered unique index)
        for (var i = 0; i < 3; i++)
        {
            (await Run<CreateProductCommand, Result<Guid>>(activity, owner, new CreateProductCommand(
                new ProductInput(null, $"NoSku {i}", null, ProductType.Goods, null, pcs, null, false, null), null, null, null))).IsSuccess.ShouldBeTrue();
        }

        // category code (nullable, filtered unique index)
        for (var i = 0; i < 3; i++)
        {
            (await Run<CreateCategoryCommand, Result<Guid>>(activity, owner, new CreateCategoryCommand(null, null, $"NoCode {i}", null))).IsSuccess.ShouldBeTrue();
        }

        (await Run<CreateCategoryCommand, Result<Guid>>(activity, owner, new CreateCategoryCommand(null, "K1", "A", null))).IsSuccess.ShouldBeTrue();
        (await Run<CreateCategoryCommand, Result<Guid>>(activity, owner, new CreateCategoryCommand(null, "k1", "B", null))).Error!.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task A_deactivated_products_sku_and_barcode_stay_reserved()
    {
        var (activity, owner) = await NewActivity();
        var pcs = (await Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(activity, owner, new ListUnitsQuery())).Value.Single(u => u.Code == "PCS").Id;
        var input = new ProductInput("SKU-R", "First", null, ProductType.Goods, null, pcs, null, false, null);

        var first = (await Run<CreateProductCommand, Result<Guid>>(activity, owner, new CreateProductCommand(input, "BC-R", null, null))).Value;
        await Run<SetProductStatusCommand, Result>(activity, owner, new SetProductStatusCommand(first, false));

        (await Run<CreateProductCommand, Result<Guid>>(activity, owner, new CreateProductCommand(input with { Name = "Second" }, null, null, null))).Error!.Code.ShouldBe("MST-1");
        (await Run<CreateProductCommand, Result<Guid>>(activity, owner, new CreateProductCommand(input with { Sku = "OTHER", Name = "Third" }, "BC-R", null, null))).Error!.Code.ShouldBe("MST-1");
    }

    [Fact]
    public async Task Location_codes_are_unique_per_warehouse_and_a_switched_off_location_keeps_its_code()
    {
        var (activity, owner) = await NewActivity();
        var warehouse = (await Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(activity, owner, new ListWarehousesQuery())).Value.Single().Id;

        var shelf = (await Run<AddLocationCommand, Result<Guid>>(activity, owner, new AddLocationCommand(warehouse, "a1", "Shelf"))).Value;
        await Run<SetLocationStatusCommand, Result>(activity, owner, new SetLocationStatusCommand(warehouse, shelf, false));

        (await Run<AddLocationCommand, Result<Guid>>(activity, owner, new AddLocationCommand(warehouse, "A1", "Again"))).Error!.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task Another_Activity_may_use_the_same_codes()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();

        (await Run<CreateUnitCommand, Result<Guid>>(activity, owner, new CreateUnitCommand("SHARED", "U", null, false))).IsSuccess.ShouldBeTrue();
        (await Run<CreateUnitCommand, Result<Guid>>(other, otherOwner, new CreateUnitCommand("SHARED", "U", null, false))).IsSuccess.ShouldBeTrue();
        (await Run<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(Party("C1"), CustomerType.Business, null))).IsSuccess.ShouldBeTrue();
        (await Run<CreateCustomerCommand, Result<Guid>>(other, otherOwner, new CreateCustomerCommand(Party("C1"), CustomerType.Business, null))).IsSuccess.ShouldBeTrue();
    }

    private static PartyInput Party(string code) => new(code, $"Party {code}", null, null, null, null, null, null, null, null);

    private Task<TResult> Run<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private async Task Override(Guid activity, string key, long value) =>
        (await _host.Run<Bmp.Application.Subscriptions.SetLimitOverrideCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.SetLimitOverrideCommand(activity, key, value, "Test room", null), platformAdmin: true))
        .IsSuccess.ShouldBeTrue();

    private async Task<Guid> MainBranch(Guid activity)
    {
        await using var db = fixture.Create(activity).Db;
        return await db.Set<Branch>().Where(b => b.IsMain).Select(b => b.Id).SingleAsync();
    }

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Unique Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }
}
