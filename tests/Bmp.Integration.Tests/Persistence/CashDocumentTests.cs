using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ERD §8.3, TAX-10: expense and income categories, drafts, posting to the cash book, voiding with a reason.</summary>
public sealed class CashDocumentTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_posted_expense_takes_its_total_out_of_the_account_with_input_tax_and_a_gapless_number()
    {
        var s = await Setup();

        var id = (await Spend(s, 100m, s.Vat)).Value;
        var draft = (await Expense(s, id)).Value;
        (draft.Status, draft.DisplayNumber, draft.NetAmount, draft.TaxAmount, draft.Total).ShouldBe((CashDocumentStatus.Draft, null, 100m, 5m, 105m));
        (await Account(s)).CurrentBalance.ShouldBe(1000m); // a draft moves nothing

        (await Post(s, id)).IsSuccess.ShouldBeTrue();
        var second = (await Spend(s, 10m, null)).Value;
        (await Post(s, second)).IsSuccess.ShouldBeTrue();

        var posted = (await Expense(s, id)).Value;
        (posted.Status, posted.DisplayNumber).ShouldBe((CashDocumentStatus.Posted, "EXP-000001"));
        (await Expense(s, second)).Value.DisplayNumber.ShouldBe("EXP-000002");
        (await Account(s)).CurrentBalance.ShouldBe(885m); // 1000 - 105 - 10
        (await Post(s, id)).Error!.Code.ShouldBe("PAY-7"); // only a draft is posted
    }

    [Fact]
    public async Task Income_brings_money_in_with_output_tax()
    {
        var s = await Setup();

        var id = (await _host.Run<CreateIncomeCommand, Result<Guid>>(
            s.Owner, new CreateIncomeCommand(s.Branch, s.IncomeCategory, s.Customer, s.Account, Today, 200m, s.Vat, "Rent"), s.Activity)).Value;
        (await _host.Run<PostIncomeCommand, Result>(s.Owner, new PostIncomeCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();

        var income = (await _host.Run<GetIncomeQuery, Result<CashDocumentView>>(s.Owner, new GetIncomeQuery(id), s.Activity)).Value;
        (income.DisplayNumber, income.Total, income.PartyName).ShouldBe(("INC-000001", 210m, "Zed"));
        (await Account(s)).CurrentBalance.ShouldBe(1210m);
    }

    [Fact]
    public async Task A_posted_document_is_never_edited_or_deleted_and_a_void_reverses_it_with_a_reason()
    {
        var s = await Setup();
        var id = (await Spend(s, 100m, s.Vat)).Value;
        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        (await _host.Run<DeleteExpenseCommand, Result>(s.Owner, new DeleteExpenseCommand(id), s.Activity)).Error!.Code.ShouldBe("PAY-7");
        (await Void(s, id, " ")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Void(s, id, "Entered twice")).IsSuccess.ShouldBeTrue();

        var voided = (await Expense(s, id)).Value;
        (voided.Status, voided.VoidReason).ShouldBe((CashDocumentStatus.Voided, "Entered twice"));
        (await Account(s)).CurrentBalance.ShouldBe(1000m);
        (await Void(s, id, "Again")).Error!.Code.ShouldBe("PAY-7");
        (await Post(s, id)).Error!.Code.ShouldBe("PAY-7");

        var draft = (await Spend(s, 1m, null)).Value;
        (await _host.Run<DeleteExpenseCommand, Result>(s.Owner, new DeleteExpenseCommand(draft), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Expense(s, draft)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Inputs_are_validated_and_categories_need_a_unique_code_and_an_active_status()
    {
        var s = await Setup();

        (await Spend(s, 0m, null)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Spend(s, 5m, null, description: " ")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await _host.Run<CreateExpenseCommand, Result<Guid>>(
            s.Owner, new CreateExpenseCommand(s.Branch, s.Category, null, s.Account, new DateOnly(2099, 1, 1), 5m, null, "Future"), s.Activity)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await _host.Run<CreateExpenseCommand, Result<Guid>>(
            s.Owner, new CreateExpenseCommand(s.Branch, Guid.NewGuid(), null, s.Account, Today, 5m, null, "x"), s.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await _host.Run<CreateExpenseCategoryCommand, Result<Guid>>(s.Owner, new CreateExpenseCategoryCommand("rent", "Rent again", null), s.Activity)).Error!.Type.ShouldBe(ErrorType.Conflict);

        (await _host.Run<SetExpenseCategoryStatusCommand, Result>(s.Owner, new SetExpenseCategoryStatusCommand(s.Category, false), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Spend(s, 5m, null)).Error!.Type.ShouldBe(ErrorType.NotFound); // a switched-off category takes no new documents
    }

    [Fact]
    public async Task Roles_and_Activities_limit_expenses()
    {
        var s = await Setup();
        var other = await Setup();
        var id = (await Spend(s, 5m, null)).Value;

        (await _host.Run<CreateExpenseCommand, Result<Guid>>(
            s.Cashier, new CreateExpenseCommand(s.Branch, s.Category, null, s.Account, Today, 5m, null, "x"), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<GetExpenseQuery, Result<CashDocumentView>>(other.Owner, new GetExpenseQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task The_database_refuses_inconsistent_totals_and_a_void_without_a_reason()
    {
        var s = await Setup();
        var id = (await Spend(s, 100m, s.Vat)).Value;

        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Expense] SET [Total] = 1 WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Expense] SET [Status] = 'Voided' WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Expense] SET [Status] = 'Posted' WHERE [Id] = {0}", id));
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Cashier, Guid Branch, Guid Customer, Guid Vat, Guid Account, Guid Category, Guid IncomeCategory);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Cash Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, null, null, null, null, null, null, null), CustomerType.Business, null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var account = (await _host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            owner, new CreateFinancialAccountCommand(FinancialAccountType.Cash, null, "CASH", "Cash", null, null, null, null, 1000m), activity)).Value;
        var category = (await _host.Run<CreateExpenseCategoryCommand, Result<Guid>>(owner, new CreateExpenseCategoryCommand("RENT", "Rent", null), activity)).Value;
        var incomeCategory = (await _host.Run<CreateIncomeCategoryCommand, Result<Guid>>(owner, new CreateIncomeCategoryCommand("OTHER", "Other income", null), activity)).Value;
        return new Scene(activity, owner, await AddMember(activity, SystemRoles.Cashier), warehouse.BranchId, customer, taxes.Single(t => t.Code == "VAT-STD").Id, account, category, incomeCategory);
    }

    private Task<Result<Guid>> Spend(Scene s, decimal amount, Guid? tax, string description = "Shop rent") =>
        _host.Run<CreateExpenseCommand, Result<Guid>>(s.Owner, new CreateExpenseCommand(s.Branch, s.Category, null, s.Account, Today, amount, tax, description), s.Activity);

    private Task<Result> Post(Scene s, Guid id) => _host.Run<PostExpenseCommand, Result>(s.Owner, new PostExpenseCommand(id), s.Activity);

    private Task<Result> Void(Scene s, Guid id, string? reason) => _host.Run<VoidExpenseCommand, Result>(s.Owner, new VoidExpenseCommand(id, reason), s.Activity);

    private Task<Result<CashDocumentView>> Expense(Scene s, Guid id) => _host.Run<GetExpenseQuery, Result<CashDocumentView>>(s.Owner, new GetExpenseQuery(id), s.Activity);

    private async Task<FinancialAccountSummary> Account(Scene s) =>
        (await _host.Run<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>>(s.Owner, new ListFinancialAccountsQuery(), s.Activity)).Value.Single(a => a.Id == s.Account);

    private async Task Sql(Scene s, string sql, Guid id)
    {
        await using var db = fixture.Create(s.Activity).Db;
        await db.Database.ExecuteSqlRawAsync(sql, id);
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
