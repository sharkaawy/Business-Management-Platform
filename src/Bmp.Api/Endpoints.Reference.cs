using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Reports;
using Bmp.Application.Sales;
using Bmp.Contracts;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Inventory;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;

namespace Bmp.Api;

internal static partial class Endpoints
{
    private static void MapReference(RouteGroupBuilder v1)
    {
        v1.MapGet("/branches", async (int? page, int? pageSize, IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListBranchesQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Branches")
            .RequireAuthorization(Policy(Permissions.Branches.View));

        v1.MapGet("/warehouses", async (int? page, int? pageSize, IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListWarehousesQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Warehouses")
            .RequireAuthorization(Policy(Permissions.Warehouses.View));

        v1.MapGet("/categories", async (int? page, int? pageSize, IHandler<ListCategoriesQuery, Result<IReadOnlyList<CategoryView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListCategoriesQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Categories")
            .RequireAuthorization(Policy(Permissions.Products.View));

        v1.MapGet("/units", async (int? page, int? pageSize, IHandler<ListUnitsQuery, Result<IReadOnlyList<UnitView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListUnitsQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Units")
            .RequireAuthorization(Policy(Permissions.Products.View));

        v1.MapGet("/taxes", async (int? page, int? pageSize, IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListTaxesQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Taxes")
            .RequireAuthorization(Policy(Permissions.Taxes.View));

        v1.MapGet("/exemption-reasons", async (int? page, int? pageSize, IHandler<ListExemptionReasonsQuery, Result<IReadOnlyList<ExemptionReasonView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListExemptionReasonsQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Taxes")
            .RequireAuthorization(Policy(Permissions.Taxes.View));

        v1.MapGet("/financial-accounts", async (bool? activeOnly, int? page, int? pageSize, IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListFinancialAccountsQuery(activeOnly ?? false), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Financial accounts")
            .RequireAuthorization(Policy(Permissions.Accounts.View));

        v1.MapGet("/expense-categories", async (int? page, int? pageSize, IHandler<ListExpenseCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListExpenseCategoriesQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Expenses")
            .RequireAuthorization(Policy(Permissions.Expenses.View));

        v1.MapGet("/income-categories", async (int? page, int? pageSize, IHandler<ListIncomeCategoriesQuery, Result<IReadOnlyList<CashCategoryView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListIncomeCategoriesQuery(), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Income")
            .RequireAuthorization(Policy(Permissions.Income.View));

        v1.MapGet("/customers/{id:guid}", async (Guid id, IHandler<GetCustomerQuery, Result<CustomerView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetCustomerQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Customers")
            .RequireAuthorization(Policy(Permissions.Customers.View));

        v1.MapPost("/customers", async (SaveCustomerRequest r, IHandler<CreateCustomerCommand, Result<Guid>> h, CancellationToken ct) =>
            {
                if (!Parse(r.CustomerType, "CustomerType", "MST-1", out CustomerType type, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new CreateCustomerCommand(Party(r.Party), type, r.CreditLimit), ct), created => ApiOutcome.Created($"{Prefix}/customers/{created}", new CreatedResponse(created)));
            })
            .WithTags("Customers")
            .RequireAuthorization(Policy(Permissions.Customers.Manage));

        v1.MapPut("/customers/{id:guid}", async (Guid id, SaveCustomerRequest r, IHandler<UpdateCustomerCommand, Result> h, CancellationToken ct) =>
            {
                if (!Parse(r.CustomerType, "CustomerType", "MST-1", out CustomerType type, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new UpdateCustomerCommand(id, Party(r.Party), type, r.CreditLimit), ct));
            })
            .WithTags("Customers")
            .RequireAuthorization(Policy(Permissions.Customers.Manage));

        v1.MapGet("/suppliers", async (string? search, int? page, int? pageSize, IHandler<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListSuppliersQuery(search, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Suppliers")
            .RequireAuthorization(Policy(Permissions.Suppliers.View));

        v1.MapGet("/suppliers/{id:guid}", async (Guid id, IHandler<GetSupplierQuery, Result<SupplierView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetSupplierQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Suppliers")
            .RequireAuthorization(Policy(Permissions.Suppliers.View));

        v1.MapPost("/suppliers", async (SaveSupplierRequest r, IHandler<CreateSupplierCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateSupplierCommand(Party(r.Party), r.BankDetails), ct), created => ApiOutcome.Created($"{Prefix}/suppliers/{created}", new CreatedResponse(created))))
            .WithTags("Suppliers")
            .RequireAuthorization(Policy(Permissions.Suppliers.Manage));

        v1.MapPut("/suppliers/{id:guid}", async (Guid id, SaveSupplierRequest r, IHandler<UpdateSupplierCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new UpdateSupplierCommand(id, Party(r.Party), r.BankDetails), ct)))
            .WithTags("Suppliers")
            .RequireAuthorization(Policy(Permissions.Suppliers.Manage));

    }
}
