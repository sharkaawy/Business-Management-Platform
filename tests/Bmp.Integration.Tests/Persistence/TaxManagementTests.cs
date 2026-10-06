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

/// <summary>TAX-1..3, TAX-7, TAX-8, CFG-5: taxes, rate versions, exemption reasons and rate resolution.</summary>
public sealed class TaxManagementTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_new_Omani_Activity_gets_linked_standard_zero_rated_and_exempt_taxes()
    {
        var (activity, owner) = await NewActivity();

        var taxes = await Taxes(activity, owner);

        taxes.Select(t => t.Code).ShouldBe(["VAT-EXEMPT", "VAT-STD", "VAT-ZERO"]);
        taxes.ShouldAllBe(t => t.IsLinked);
        taxes.Single(t => t.Code == "VAT-STD").CurrentRate.ShouldBe(5m);
        taxes.Single(t => t.Code == "VAT-ZERO").CurrentRate.ShouldBe(0m);
        taxes.Single(t => t.Code == "VAT-EXEMPT").TaxType.ShouldBe(TaxType.Exempt);
    }

    [Fact]
    public async Task A_linked_tax_resolves_its_rate_from_the_catalogue_on_the_given_date()
    {
        var (activity, owner) = await NewActivity();
        var standard = (await Taxes(activity, owner)).Single(t => t.Code == "VAT-STD");

        (await Resolve(activity, owner, standard.Id, new DateOnly(2026, 1, 1))).Value.Rate.ShouldBe(5m);
        (await Resolve(activity, owner, standard.Id, new DateOnly(2020, 1, 1))).Error!.Code.ShouldBe("TAX-7"); // before VAT existed
    }

    [Fact]
    public async Task A_rate_change_is_a_new_version_and_documents_use_the_rate_effective_on_their_date()
    {
        var (activity, owner) = await NewActivity();
        var id = (await CreateTax(activity, owner, "LOCAL", TaxType.Standard, 5m, new DateOnly(2025, 1, 1))).Value;

        (await Call<AddTaxRateCommand, Result>(activity, owner, new AddTaxRateCommand(id, 7m, new DateOnly(2026, 6, 1)))).IsSuccess.ShouldBeTrue();

        (await Resolve(activity, owner, id, new DateOnly(2025, 12, 31))).Value.Rate.ShouldBe(5m);
        (await Resolve(activity, owner, id, new DateOnly(2026, 5, 31))).Value.Rate.ShouldBe(5m);
        (await Resolve(activity, owner, id, new DateOnly(2026, 6, 1))).Value.Rate.ShouldBe(7m);
        (await Resolve(activity, owner, id, new DateOnly(2024, 12, 31))).Error!.Code.ShouldBe("TAX-7");

        var rates = (await Taxes(activity, owner)).Single(t => t.Id == id).Rates;
        rates.Select(r => (r.Rate, r.EffectiveTo)).ShouldBe([(5m, (DateOnly?)new DateOnly(2026, 6, 1)), (7m, null)]);
    }

    [Fact]
    public async Task A_new_rate_version_must_start_after_the_latest_one()
    {
        var (activity, owner) = await NewActivity();
        var id = (await CreateTax(activity, owner, "LOCAL", TaxType.Standard, 5m, new DateOnly(2025, 1, 1))).Value;

        (await Call<AddTaxRateCommand, Result>(activity, owner, new AddTaxRateCommand(id, 6m, new DateOnly(2025, 1, 1)))).Error!.Code.ShouldBe("TAX-7");
        (await Call<AddTaxRateCommand, Result>(activity, owner, new AddTaxRateCommand(id, 6m, new DateOnly(2024, 1, 1)))).Error!.Code.ShouldBe("TAX-7");
    }

    [Fact]
    public async Task A_linked_tax_takes_no_local_rate_versions()
    {
        var (activity, owner) = await NewActivity();
        var standard = (await Taxes(activity, owner)).Single(t => t.Code == "VAT-STD");

        (await Call<AddTaxRateCommand, Result>(activity, owner, new AddTaxRateCommand(standard.Id, 9m, new DateOnly(2030, 1, 1)))).Error!.Code.ShouldBe("TAX-1");
    }

    [Fact]
    public async Task Zero_rated_and_exempt_taxes_are_always_zero_and_standard_rates_stay_within_0_to_100()
    {
        var (activity, owner) = await NewActivity();
        var from = new DateOnly(2025, 1, 1);

        (await CreateTax(activity, owner, "Z1", TaxType.ZeroRated, 0m, from)).IsSuccess.ShouldBeTrue();
        (await CreateTax(activity, owner, "Z2", TaxType.ZeroRated, 5m, from)).Error!.Code.ShouldBe("TAX-2");
        (await CreateTax(activity, owner, "E1", TaxType.Exempt, 1m, from)).Error!.Code.ShouldBe("TAX-2");
        (await CreateTax(activity, owner, "S1", TaxType.Standard, 100.5m, from)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await CreateTax(activity, owner, "S2", TaxType.Standard, -1m, from)).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task Tax_codes_are_unique_per_Activity_and_a_tax_can_only_be_deactivated()
    {
        var (activity, owner) = await NewActivity();

        (await CreateTax(activity, owner, "vat-std", TaxType.Standard, 5m, new DateOnly(2025, 1, 1))).Error!.Type.ShouldBe(ErrorType.Conflict);

        var id = (await CreateTax(activity, owner, "OTHER", TaxType.Standard, 3m, new DateOnly(2025, 1, 1))).Value;
        (await Call<SetTaxStatusCommand, Result>(activity, owner, new SetTaxStatusCommand(id, false))).IsSuccess.ShouldBeTrue();
        (await Taxes(activity, owner)).Single(t => t.Id == id).Status.ShouldBe(RecordStatus.Inactive);
        (await Resolve(activity, owner, id, new DateOnly(2026, 1, 1))).IsSuccess.ShouldBeTrue(); // issued documents still resolve it
    }

    [Fact]
    public async Task Exemption_reasons_are_unique_per_Activity_and_can_be_switched_off()
    {
        var (activity, owner) = await NewActivity();

        var id = (await Call<CreateExemptionReasonCommand, Result<Guid>>(activity, owner, new CreateExemptionReasonCommand("export", "Exported goods", null))).Value;
        (await Call<CreateExemptionReasonCommand, Result<Guid>>(activity, owner, new CreateExemptionReasonCommand("EXPORT", "Again", null))).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await Call<CreateExemptionReasonCommand, Result<Guid>>(activity, owner, new CreateExemptionReasonCommand("BLANK", " ", null))).Error!.Type.ShouldBe(ErrorType.Validation);

        (await Call<SetExemptionReasonStatusCommand, Result>(activity, owner, new SetExemptionReasonStatusCommand(id, false))).IsSuccess.ShouldBeTrue();
        var reasons = (await Call<ListExemptionReasonsQuery, Result<IReadOnlyList<ExemptionReasonView>>>(activity, owner, new ListExemptionReasonsQuery())).Value;
        reasons.Single().Status.ShouldBe(RecordStatus.Inactive);
    }

    [Fact]
    public async Task Only_holders_of_Taxes_Manage_may_change_taxes()
    {
        var (activity, owner) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier); // Taxes.View only

        (await Taxes(activity, cashier)).ShouldNotBeEmpty();
        (await CreateTax(activity, cashier, "NOPE", TaxType.Standard, 1m, new DateOnly(2025, 1, 1))).Error!.Code.ShouldBe("ROL-6");
    }

    private async Task<IReadOnlyList<TaxView>> Taxes(Guid activity, Guid user) =>
        (await Call<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(activity, user, new ListTaxesQuery())).Value;

    private Task<Result<Guid>> CreateTax(Guid activity, Guid user, string code, TaxType type, decimal rate, DateOnly from) =>
        Call<CreateTaxCommand, Result<Guid>>(activity, user, new CreateTaxCommand(code, $"Tax {code}", null, type, rate, from));

    private async Task<Result<ResolvedTax>> Resolve(Guid activity, Guid user, Guid taxId, DateOnly date)
    {
        using var scope = _host.Scope(user, activity);
        return await scope.ServiceProvider.GetRequiredService<ITaxRateResolver>().ResolveAsync(taxId, date);
    }

    private Task<TResult> Call<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Tax Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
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
