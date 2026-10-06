using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>MST-1 (SKU, barcode), MST-3..6, MST-7 (category in use), PLN-8 (MAX_PRODUCTS): products, units and prices.</summary>
public sealed class ProductManagementTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly FakeUsage _usage = new();
    private readonly HostHarness _host = new(fixture.ConnectionString);
    private HostHarness? _locked;

    public void Dispose()
    {
        _host.Dispose();
        _locked?.Dispose();
    }

    [Fact]
    public async Task A_new_product_gets_its_base_unit_row_with_factor_one_and_a_price()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");

        var id = (await Create(activity, owner, "Pen", pcs, sku: "pen-1", barcode: "6281000000001", price: 1.5m, minPrice: 1m)).Value;
        var product = (await Call<GetProductQuery, Result<ProductView>>(activity, owner, new GetProductQuery(id))).Value;

        product.BaseUnitCode.ShouldBe("PCS");
        var unit = product.Units.Single();
        (unit.IsBase, unit.ConversionFactor, unit.Barcode, unit.Price, unit.MinPrice).ShouldBe((true, 1m, "6281000000001", 1.5m, 1m));
        product.Status.ShouldBe(RecordStatus.Active);
    }

    [Fact]
    public async Task SKU_and_barcode_are_unique_per_Activity_and_blank_values_never_clash()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");

        (await Create(activity, owner, "A", pcs, sku: "SKU-1", barcode: "111")).IsSuccess.ShouldBeTrue();
        (await Create(activity, owner, "B", pcs, sku: "sku-1")).Error!.Code.ShouldBe("MST-1");
        (await Create(activity, owner, "C", pcs, barcode: "111")).Error!.Code.ShouldBe("MST-1");
        (await Create(activity, owner, "D", pcs)).IsSuccess.ShouldBeTrue();
        (await Create(activity, owner, "E", pcs)).IsSuccess.ShouldBeTrue();
        (await Create(other, otherOwner, "F", await UnitId(other, otherOwner, "PCS"), sku: "SKU-1", barcode: "111")).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task A_service_cannot_track_inventory()
    {
        var (activity, owner) = await NewActivity();
        var srv = await UnitId(activity, owner, "SRV");

        (await Create(activity, owner, "Repair", srv, type: ProductType.Service, track: true)).Error!.Code.ShouldBe("MST-3");
        (await Create(activity, owner, "Repair", srv, type: ProductType.Service, track: false)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Extra_units_carry_a_factor_to_the_base_unit_and_their_own_barcode_and_price()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var box = await UnitId(activity, owner, "BOX");
        var id = (await Create(activity, owner, "Pen", pcs, price: 1m)).Value;

        (await Call<AddProductUnitCommand, Result>(activity, owner, new AddProductUnitCommand(id, box, 12m, "BOX-BC"))).IsSuccess.ShouldBeTrue();
        (await Call<SetProductPriceCommand, Result>(activity, owner, new SetProductPriceCommand(id, box, 11m, null))).IsSuccess.ShouldBeTrue();

        var product = (await Call<GetProductQuery, Result<ProductView>>(activity, owner, new GetProductQuery(id))).Value;
        product.Units.Select(u => (u.UnitCode, u.ConversionFactor, u.Barcode, u.Price)).ShouldBe([("PCS", 1m, null, 1m), ("BOX", 12m, "BOX-BC", 11m)]);

        (await Call<AddProductUnitCommand, Result>(activity, owner, new AddProductUnitCommand(id, box, 6m, null))).Error!.Type.ShouldBe(ErrorType.Conflict);
        var carton = await UnitId(activity, owner, "CTN");
        (await Call<AddProductUnitCommand, Result>(activity, owner, new AddProductUnitCommand(id, carton, 0m, null))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Call<AddProductUnitCommand, Result>(activity, owner, new AddProductUnitCommand(id, carton, 1.1234567m, null))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Call<AddProductUnitCommand, Result>(activity, owner, new AddProductUnitCommand(id, carton, 24m, "BOX-BC"))).Error!.Code.ShouldBe("MST-1");
    }

    [Fact]
    public async Task The_base_unit_cannot_be_removed_and_removing_a_unit_drops_its_price()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var box = await UnitId(activity, owner, "BOX");
        var id = (await Create(activity, owner, "Pen", pcs)).Value;
        await Call<AddProductUnitCommand, Result>(activity, owner, new AddProductUnitCommand(id, box, 12m, null));
        await Call<SetProductPriceCommand, Result>(activity, owner, new SetProductPriceCommand(id, box, 11m, null));

        (await Call<RemoveProductUnitCommand, Result>(activity, owner, new RemoveProductUnitCommand(id, pcs))).Error!.Code.ShouldBe("MST-5");
        (await Call<RemoveProductUnitCommand, Result>(activity, owner, new RemoveProductUnitCommand(id, box))).IsSuccess.ShouldBeTrue();

        var product = (await Call<GetProductQuery, Result<ProductView>>(activity, owner, new GetProductQuery(id))).Value;
        product.Units.Single().UnitCode.ShouldBe("PCS");
    }

    [Fact]
    public async Task Prices_must_be_valid_and_need_their_own_permission()
    {
        var (activity, owner) = await NewActivity();
        var sales = await AddMember(activity, SystemRoles.Sales);       // Products.View only
        var manager = await AddMember(activity, SystemRoles.Manager);   // Manage + ManagePrices
        var pcs = await UnitId(activity, owner, "PCS");
        var id = (await Create(activity, owner, "Pen", pcs)).Value;

        (await Call<SetProductPriceCommand, Result>(activity, owner, new SetProductPriceCommand(id, pcs, -1m, null))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Call<SetProductPriceCommand, Result>(activity, owner, new SetProductPriceCommand(id, pcs, 5m, 6m))).Error!.Type.ShouldBe(ErrorType.Validation); // min above price
        (await Call<SetProductPriceCommand, Result>(activity, owner, new SetProductPriceCommand(id, Guid.NewGuid(), 5m, null))).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Call<SetProductPriceCommand, Result>(activity, sales, new SetProductPriceCommand(id, pcs, 5m, null))).Error!.Code.ShouldBe("ROL-6");
        (await Call<SetProductPriceCommand, Result>(activity, manager, new SetProductPriceCommand(id, pcs, 5.1239m, 4m))).IsSuccess.ShouldBeTrue();

        var price = (await Call<GetProductQuery, Result<ProductView>>(activity, owner, new GetProductQuery(id))).Value.Units.Single();
        (price.Price, price.MinPrice).ShouldBe((5.124m, 4m));
    }

    [Fact]
    public async Task Creating_a_product_with_a_price_needs_the_price_permission()
    {
        var (activity, _) = await NewActivity();
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper); // Products.Manage without ManagePrices
        var pcs = await UnitId(activity, storekeeper, "PCS");

        (await Create(activity, storekeeper, "Priced", pcs, price: 2m)).Error!.Code.ShouldBe("MST-6");
        (await Create(activity, storekeeper, "Unpriced", pcs)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task References_must_exist_and_be_active_and_belong_to_the_Activity()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var foreignCategory = (await Call<CreateCategoryCommand, Result<Guid>>(other, otherOwner, new CreateCategoryCommand(null, null, "Foreign", null))).Value;
        var foreignUnit = await UnitId(other, otherOwner, "PCS");
        var tax = (await Call<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(activity, owner, new ListTaxesQuery())).Value.First(t => t.Code == "VAT-STD");

        (await Create(activity, owner, "X", pcs, categoryId: foreignCategory)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Create(activity, owner, "X", foreignUnit)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Create(activity, owner, "X", pcs, taxId: Guid.NewGuid())).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Create(activity, owner, "X", pcs, taxId: tax.Id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task A_category_with_active_products_cannot_be_deactivated()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var category = (await Call<CreateCategoryCommand, Result<Guid>>(activity, owner, new CreateCategoryCommand(null, null, "Stationery", null))).Value;
        var product = (await Create(activity, owner, "Pen", pcs, categoryId: category)).Value;

        (await Call<SetCategoryStatusCommand, Result>(activity, owner, new SetCategoryStatusCommand(category, false))).Error!.Code.ShouldBe("MST-7");

        await Call<SetProductStatusCommand, Result>(activity, owner, new SetProductStatusCommand(product, false));
        (await Call<SetCategoryStatusCommand, Result>(activity, owner, new SetCategoryStatusCommand(category, false))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task The_trial_plan_caps_active_products_and_deactivating_frees_a_slot()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        await Override(activity, LimitKeys.MaxProducts, 2);

        var first = (await Create(activity, owner, "One", pcs)).Value;
        (await Create(activity, owner, "Two", pcs)).IsSuccess.ShouldBeTrue();
        (await Create(activity, owner, "Three", pcs)).Error!.Code.ShouldBe("PLN-8");

        await Call<SetProductStatusCommand, Result>(activity, owner, new SetProductStatusCommand(first, false));
        var third = (await Create(activity, owner, "Three", pcs)).Value;
        (await Call<SetProductStatusCommand, Result>(activity, owner, new SetProductStatusCommand(first, true))).Error!.Code.ShouldBe("PLN-8");
        third.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Inventory_tracking_and_the_base_unit_lock_once_the_product_is_in_use()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var box = await UnitId(activity, owner, "BOX");
        var id = (await Create(activity, owner, "Pen", pcs, track: true)).Value;
        var input = Input("Pen", pcs, ProductType.Goods, null, null, null, track: true);

        // nothing uses it yet: the base unit may change (no other units or prices) and tracking may be switched
        (await Call<UpdateProductCommand, Result>(activity, owner, new UpdateProductCommand(id, input with { BaseUnitId = box }))).IsSuccess.ShouldBeTrue();
        (await Call<UpdateProductCommand, Result>(activity, owner, new UpdateProductCommand(id, input with { BaseUnitId = box, TrackInventory = false }))).IsSuccess.ShouldBeTrue();

        _usage.Movements.Add(id);
        _locked = new HostHarness(fixture.ConnectionString, s => s.AddSingleton<IProductUsageRule>(_usage));
        (await CallLocked<UpdateProductCommand, Result>(activity, owner, new UpdateProductCommand(id, input with { BaseUnitId = box, TrackInventory = true }))).Error!.Code.ShouldBe("MST-4");
        (await CallLocked<UpdateProductCommand, Result>(activity, owner, new UpdateProductCommand(id, input with { BaseUnitId = box, TrackInventory = false, Name = "Renamed" }))).IsSuccess.ShouldBeTrue();

        _usage.Documents.Add(id);
        (await CallLocked<UpdateProductCommand, Result>(activity, owner, new UpdateProductCommand(id, input with { BaseUnitId = pcs, TrackInventory = false }))).Error!.Code.ShouldBe("MST-5");
        (await CallLocked<RemoveProductUnitCommand, Result>(activity, owner, new RemoveProductUnitCommand(id, pcs))).Error!.Code.ShouldBe("MST-5");
    }

    [Fact]
    public async Task The_base_unit_cannot_change_once_the_product_has_other_units_or_prices()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var kg = await UnitId(activity, owner, "KG");
        var id = (await Create(activity, owner, "Rice", pcs, price: 2m)).Value;

        (await Call<UpdateProductCommand, Result>(activity, owner, new UpdateProductCommand(id, Input("Rice", kg, ProductType.Goods, null, null, null)))).Error!.Code.ShouldBe("MST-5");
    }

    [Fact]
    public async Task Products_are_found_by_name_sku_or_barcode_and_filtered_by_category_and_status()
    {
        var (activity, owner) = await NewActivity();
        var pcs = await UnitId(activity, owner, "PCS");
        var category = (await Call<CreateCategoryCommand, Result<Guid>>(activity, owner, new CreateCategoryCommand(null, null, "Drinks", null))).Value;
        await Create(activity, owner, "Orange Juice", pcs, sku: "OJ-1", barcode: "999", categoryId: category);
        var off = (await Create(activity, owner, "Apple Juice", pcs, sku: "AJ-1")).Value;
        await Call<SetProductStatusCommand, Result>(activity, owner, new SetProductStatusCommand(off, false));

        (await Find(activity, owner, new ListProductsQuery("juice"))).Select(p => p.Name).ShouldBe(["Apple Juice", "Orange Juice"]);
        (await Find(activity, owner, new ListProductsQuery("OJ-"))).Single().Name.ShouldBe("Orange Juice");
        (await Find(activity, owner, new ListProductsQuery("999"))).Single().Name.ShouldBe("Orange Juice");
        (await Find(activity, owner, new ListProductsQuery(null, category))).Single().CategoryName.ShouldBe("Drinks");
        (await Find(activity, owner, new ListProductsQuery(null, null, RecordStatus.Inactive))).Single().Name.ShouldBe("Apple Juice");
    }

    [Fact]
    public async Task Another_Activitys_product_is_not_found()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var foreign = (await Create(other, otherOwner, "Foreign", await UnitId(other, otherOwner, "PCS"))).Value;

        (await Call<GetProductQuery, Result<ProductView>>(activity, owner, new GetProductQuery(foreign))).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Call<SetProductStatusCommand, Result>(activity, owner, new SetProductStatusCommand(foreign, false))).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    private sealed class FakeUsage : IProductUsageRule
    {
        public HashSet<Guid> Movements { get; } = [];

        public HashSet<Guid> Documents { get; } = [];

        public Task<bool> HasStockMovementsAsync(Guid productId, CancellationToken cancellationToken) => Task.FromResult(Movements.Contains(productId));

        public Task<bool> IsUsedInDocumentsAsync(Guid productId, CancellationToken cancellationToken) => Task.FromResult(Documents.Contains(productId));
    }

    private static ProductInput Input(
        string name, Guid baseUnit, ProductType type, Guid? category, Guid? tax, string? sku, bool track = false) =>
        new(sku, name, null, type, category, baseUnit, tax, track, null);

    private Task<Result<Guid>> Create(
        Guid activity, Guid user, string name, Guid baseUnit, string? sku = null, string? barcode = null, decimal? price = null, decimal? minPrice = null,
        ProductType type = ProductType.Goods, bool track = false, Guid? categoryId = null, Guid? taxId = null) =>
        Call<CreateProductCommand, Result<Guid>>(activity, user, new CreateProductCommand(Input(name, baseUnit, type, categoryId, taxId, sku, track), barcode, price, minPrice));

    private async Task<IReadOnlyList<ProductView>> Find(Guid activity, Guid user, ListProductsQuery query) =>
        (await Call<ListProductsQuery, Result<IReadOnlyList<ProductView>>>(activity, user, query)).Value;

    private async Task<Guid> UnitId(Guid activity, Guid user, string code) =>
        (await Call<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(activity, user, new ListUnitsQuery())).Value.Single(u => u.Code == code).Id;

    private async Task Override(Guid activity, string key, long value) =>
        (await _host.Run<Bmp.Application.Subscriptions.SetLimitOverrideCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.SetLimitOverrideCommand(activity, key, value, "Test room", null), platformAdmin: true))
        .IsSuccess.ShouldBeTrue();

    private Task<TResult> Call<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private Task<TResult> CallLocked<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _locked!.Run<TRequest, TResult>(user, request, activity);

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Product Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }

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
