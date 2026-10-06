using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>MST-1 (unique codes), MST-2 (credit limit permission), ACT-11-style tax number format: customers and suppliers.</summary>
public sealed class PartyManagementTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Customer_codes_are_unique_per_Activity_whatever_their_case()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();

        (await CreateCustomer(activity, owner, "acme")).IsSuccess.ShouldBeTrue();
        (await CreateCustomer(activity, owner, "ACME")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await CreateCustomer(other, otherOwner, "ACME")).IsSuccess.ShouldBeTrue(); // another Activity may reuse it
        (await CreateCustomer(activity, owner, "bad code!")).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task Supplier_codes_are_unique_per_Activity_and_customers_and_suppliers_do_not_clash()
    {
        var (activity, owner) = await NewActivity();

        (await CreateSupplier(activity, owner, "same")).IsSuccess.ShouldBeTrue();
        (await CreateSupplier(activity, owner, "SAME")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await CreateCustomer(activity, owner, "SAME")).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Fields_are_validated_and_all_problems_are_reported_together()
    {
        var (activity, owner) = await NewActivity();
        var bad = new PartyInput("V1", " ", null, "bad tax!", null, "not-an-email", null, null, null, -5);

        var result = await Call<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(bad, CustomerType.Business, null));

        result.Error!.Type.ShouldBe(ErrorType.Validation);
        result.Error.Details!.Keys.ShouldBe(["Name", "TaxNumber", "Email", "PaymentTermDays"], ignoreOrder: true);

        var good = new PartyInput("V2", "Good", null, "OM1234567", "+96890000000", "a@b.om", null, null, null, 30);
        (await Call<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(good, CustomerType.Business, -1m))).Error!.Details!.ContainsKey("CreditLimit").ShouldBeTrue();
        (await Call<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(good, CustomerType.Business, 100m))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task A_credit_limit_is_stored_at_three_decimals_and_blank_means_no_limit()
    {
        var (activity, owner) = await NewActivity();
        await Call<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(Party("LIM"), CustomerType.Individual, 250.12345m));
        await CreateCustomer(activity, owner, "NOLIM");

        var customers = await Customers(activity, owner);

        customers.Single(c => c.Code == "LIM").CreditLimit.ShouldBe(250.123m);
        customers.Single(c => c.Code == "NOLIM").CreditLimit.ShouldBeNull();
    }

    [Fact]
    public async Task Setting_or_changing_a_credit_limit_needs_its_own_permission()
    {
        var (activity, owner) = await NewActivity();
        var sales = await AddMember(activity, SystemRoles.Sales); // Customers.Manage without ManageCreditLimit

        (await CreateCustomer(activity, sales, "S1")).IsSuccess.ShouldBeTrue();
        (await Call<CreateCustomerCommand, Result<Guid>>(activity, sales, new CreateCustomerCommand(Party("S2"), CustomerType.Business, 500m))).Error!.Code.ShouldBe("MST-2");

        var id = (await Call<CreateCustomerCommand, Result<Guid>>(activity, owner, new CreateCustomerCommand(Party("S3"), CustomerType.Business, 500m))).Value;
        var party = Party("S3") with { Name = "Renamed" };

        // other fields may change, the limit may not
        (await Call<UpdateCustomerCommand, Result>(activity, sales, new UpdateCustomerCommand(id, party, CustomerType.Business, 500m))).IsSuccess.ShouldBeTrue();
        (await Call<UpdateCustomerCommand, Result>(activity, sales, new UpdateCustomerCommand(id, party, CustomerType.Business, 900m))).Error!.Code.ShouldBe("MST-2");
        (await Call<UpdateCustomerCommand, Result>(activity, sales, new UpdateCustomerCommand(id, party, CustomerType.Business, null))).Error!.Code.ShouldBe("MST-2");
        (await Call<UpdateCustomerCommand, Result>(activity, owner, new UpdateCustomerCommand(id, party, CustomerType.Business, 900m))).IsSuccess.ShouldBeTrue();

        var customer = (await Customers(activity, owner)).Single(c => c.Id == id);
        customer.Name.ShouldBe("Renamed");
        customer.CreditLimit.ShouldBe(900m);
    }

    [Fact]
    public async Task Customers_and_suppliers_can_be_found_by_name_code_or_phone_and_switched_off()
    {
        var (activity, owner) = await NewActivity();
        var id = (await CreateCustomer(activity, owner, "FIND1", name: "Zeta Trading", phone: "99112233")).Value;
        await CreateCustomer(activity, owner, "OTHER", name: "Other Co");

        (await Customers(activity, owner, "zeta")).Select(c => c.Code).ShouldBe(["FIND1"]);
        (await Customers(activity, owner, "find")).Select(c => c.Code).ShouldBe(["FIND1"]);
        (await Customers(activity, owner, "9911")).Select(c => c.Code).ShouldBe(["FIND1"]);

        (await Call<SetCustomerStatusCommand, Result>(activity, owner, new SetCustomerStatusCommand(id, false))).IsSuccess.ShouldBeTrue();
        (await Customers(activity, owner, "zeta")).Single().Status.ShouldBe(RecordStatus.Inactive);

        var supplier = (await CreateSupplier(activity, owner, "SUP1")).Value;
        (await Call<SetSupplierStatusCommand, Result>(activity, owner, new SetSupplierStatusCommand(supplier, false))).IsSuccess.ShouldBeTrue();
        (await Call<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>>(activity, owner, new ListSuppliersQuery("sup1"))).Value.Single().Status.ShouldBe(RecordStatus.Inactive);
    }

    [Fact]
    public async Task One_Activity_never_sees_or_edits_another_Activitys_parties()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var foreign = (await CreateCustomer(other, otherOwner, "FOREIGN")).Value;

        (await Customers(activity, owner)).ShouldBeEmpty();
        (await Call<SetCustomerStatusCommand, Result>(activity, owner, new SetCustomerStatusCommand(foreign, false))).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Viewing_and_managing_follow_the_customer_and_supplier_permissions()
    {
        var (activity, _) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier);         // Customers.View only
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper); // Suppliers.View only

        (await Customers(activity, cashier)).ShouldBeEmpty();
        (await CreateCustomer(activity, cashier, "NOPE")).Error!.Code.ShouldBe("ROL-6");
        (await Call<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>>(activity, storekeeper, new ListSuppliersQuery())).IsSuccess.ShouldBeTrue();
        (await CreateSupplier(activity, storekeeper, "NOPE")).Error!.Code.ShouldBe("ROL-6");
    }

    private static PartyInput Party(string code, string? name = null, string? phone = null) =>
        new(code, name ?? $"Party {code}", null, null, phone, null, null, null, null, null);

    private Task<Result<Guid>> CreateCustomer(Guid activity, Guid user, string code, string? name = null, string? phone = null) =>
        Call<CreateCustomerCommand, Result<Guid>>(activity, user, new CreateCustomerCommand(Party(code, name, phone), CustomerType.Business, null));

    private Task<Result<Guid>> CreateSupplier(Guid activity, Guid user, string code) =>
        Call<CreateSupplierCommand, Result<Guid>>(activity, user, new CreateSupplierCommand(Party(code), null));

    private async Task<IReadOnlyList<CustomerView>> Customers(Guid activity, Guid user, string? search = null) =>
        (await Call<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>>(activity, user, new ListCustomersQuery(search))).Value;

    private Task<TResult> Call<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Party Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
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
