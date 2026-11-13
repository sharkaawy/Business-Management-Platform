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
    private static void MapFinance(RouteGroupBuilder v1)
    {
        v1.MapPost("/payments/{id:guid}/refund", async (Guid id, RefundPaymentRequest r, IHandler<RefundPaymentCommand, Result<Guid>> h, CancellationToken ct) =>
            {
                if (!Parse(r.Method, "Method", "PAY-1", out PaymentMethodKind method, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new RefundPaymentCommand(id, r.Amount, r.Reason, r.FinancialAccountId, method, r.PaymentDate), ct), created => ApiOutcome.Created($"{Prefix}/payments/{created}", new CreatedResponse(created)));
            })
            .WithTags("Payments")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Payments.Refund));

        v1.MapPost("/payments/{id:guid}/void", async (Guid id, ReasonRequest r, IHandler<VoidPaymentCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new VoidPaymentCommand(id, r.Reason), ct)))
            .WithTags("Payments")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Payments.Void));

        v1.MapPost("/payments/{id:guid}/allocations", async (Guid id, AllocatePaymentRequest r, IHandler<AllocatePaymentCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new AllocatePaymentCommand(id, r.InvoiceId, r.Amount), ct)))
            .WithTags("Payments")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Payments.Allocate));

        v1.MapPost("/payments/{id:guid}/cheque", async (Guid id, ClearChequeRequest r, IHandler<ClearChequeCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ClearChequeCommand(id, r.Cleared, r.ClearedOn), ct)))
            .WithTags("Payments")
            .RequireAuthorization(Policy(Permissions.Payments.Allocate));

        v1.MapPost("/online-payments", async (InitiateOnlinePaymentRequest r, IHandler<InitiateOnlinePaymentCommand, Result<InitiatedOnlinePayment>> h, CancellationToken ct) =>
            {
                if (r.SuccessUrl is null || r.CancelUrl is null) { return ApiOutcome.Fail(Error.Validation("OPY-2", "Errors.Validation", new Dictionary<string, string[]> { ["SuccessUrl"] = ["Errors.OnlinePayments.UrlInvalid"] })); }
                return ApiOutcome.From(await h.HandleAsync(new InitiateOnlinePaymentCommand(r.InvoiceId, r.GatewayCode, r.SuccessUrl, r.CancelUrl), ct), ApiOutcome.Ok);
            })
            .WithTags("Online payments")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.OnlinePayments.Initiate));

        v1.MapGet("/online-payments/{reference}", async (string reference, IHandler<GetOnlinePaymentQuery, Result<OnlinePaymentView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetOnlinePaymentQuery(reference), ct), ApiOutcome.Ok))
            .WithTags("Online payments")
            .RequireAuthorization(Policy(Permissions.OnlinePayments.View));

        v1.MapPost("/online-payments/{id:guid}/refresh", async (Guid id, IHandler<RefreshOnlinePaymentCommand, Result<OnlinePaymentView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RefreshOnlinePaymentCommand(id), ct), ApiOutcome.Ok))
            .WithTags("Online payments")
            .RequireAuthorization(Policy(Permissions.OnlinePayments.Initiate));

        v1.MapPost("/online-payments/{id:guid}/refund", async (Guid id, RefundOnlinePaymentRequest r, IHandler<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RefundOnlinePaymentCommand(id, r.Amount, r.Reason), ct), ApiOutcome.Ok))
            .WithTags("Online payments")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.OnlinePayments.Refund));

        v1.MapGet("/expenses", async (CashDocumentStatus? status, int? page, int? pageSize, IHandler<ListExpensesQuery, Result<IReadOnlyList<CashDocumentView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListExpensesQuery(status, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Expenses")
            .RequireAuthorization(Policy(Permissions.Expenses.View));

        v1.MapGet("/expenses/{id:guid}", async (Guid id, IHandler<GetExpenseQuery, Result<CashDocumentView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetExpenseQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Expenses")
            .RequireAuthorization(Policy(Permissions.Expenses.View));

        v1.MapPost("/expenses", async (CreateExpenseRequest r, IHandler<CreateExpenseCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateExpenseCommand(r.BranchId, r.CategoryId, r.SupplierId, r.FinancialAccountId, r.Date, r.Amount, r.TaxId, r.Description), ct), created => ApiOutcome.Created($"{Prefix}/expenses/{created}", new CreatedResponse(created))))
            .WithTags("Expenses")
            .RequireAuthorization(Policy(Permissions.Expenses.Manage));

        v1.MapPost("/expenses/{id:guid}/post", async (Guid id, IHandler<PostExpenseCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostExpenseCommand(id), ct)))
            .WithTags("Expenses")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Expenses.Manage));

        v1.MapPost("/expenses/{id:guid}/void", async (Guid id, ReasonRequest r, IHandler<VoidExpenseCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new VoidExpenseCommand(id, r.Reason), ct)))
            .WithTags("Expenses")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Expenses.Manage));

        v1.MapDelete("/expenses/{id:guid}", async (Guid id, IHandler<DeleteExpenseCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new DeleteExpenseCommand(id), ct)))
            .WithTags("Expenses")
            .RequireAuthorization(Policy(Permissions.Expenses.Manage));

        v1.MapGet("/income", async (CashDocumentStatus? status, int? page, int? pageSize, IHandler<ListIncomeQuery, Result<IReadOnlyList<CashDocumentView>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListIncomeQuery(status, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Income")
            .RequireAuthorization(Policy(Permissions.Income.View));

        v1.MapGet("/income/{id:guid}", async (Guid id, IHandler<GetIncomeQuery, Result<CashDocumentView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetIncomeQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Income")
            .RequireAuthorization(Policy(Permissions.Income.View));

        v1.MapPost("/income", async (CreateIncomeRequest r, IHandler<CreateIncomeCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateIncomeCommand(r.BranchId, r.CategoryId, r.CustomerId, r.FinancialAccountId, r.Date, r.Amount, r.TaxId, r.Description), ct), created => ApiOutcome.Created($"{Prefix}/income/{created}", new CreatedResponse(created))))
            .WithTags("Income")
            .RequireAuthorization(Policy(Permissions.Income.Manage));

        v1.MapPost("/income/{id:guid}/post", async (Guid id, IHandler<PostIncomeCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostIncomeCommand(id), ct)))
            .WithTags("Income")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Income.Manage));

        v1.MapPost("/income/{id:guid}/void", async (Guid id, ReasonRequest r, IHandler<VoidIncomeCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new VoidIncomeCommand(id, r.Reason), ct)))
            .WithTags("Income")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Income.Manage));

        v1.MapDelete("/income/{id:guid}", async (Guid id, IHandler<DeleteIncomeCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new DeleteIncomeCommand(id), ct)))
            .WithTags("Income")
            .RequireAuthorization(Policy(Permissions.Income.Manage));

    }
}
