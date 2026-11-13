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
    private static void MapSalesDocuments(RouteGroupBuilder v1)
    {
        v1.MapPut("/sales-invoices/{id:guid}", async (Guid id, ReviseSalesInvoiceRequest r, IHandler<ReviseSalesInvoiceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ReviseSalesInvoiceCommand(id, r.InvoiceDate, r.DueDate, r.WarehouseId, r.Notes, SaleLines(r.Lines)), ct)))
            .WithTags("Sales invoices")
            .RequireAuthorization(Policy(Permissions.Invoices.Create));

        v1.MapDelete("/sales-invoices/{id:guid}", async (Guid id, IHandler<DeleteSalesInvoiceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new DeleteSalesInvoiceCommand(id), ct)))
            .WithTags("Sales invoices")
            .RequireAuthorization(Policy(Permissions.Invoices.Create));

        v1.MapPost("/sales-invoices/{id:guid}/cancel", async (Guid id, ReasonRequest r, IHandler<CancelSalesInvoiceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CancelSalesInvoiceCommand(id, r.Reason), ct)))
            .WithTags("Sales invoices")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Invoices.Cancel));

        v1.MapPut("/sales-invoices/{id:guid}/notes", async (Guid id, NotesRequest r, IHandler<UpdateSalesInvoiceNotesCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new UpdateSalesInvoiceNotesCommand(id, r.Notes), ct)))
            .WithTags("Sales invoices")
            .RequireAuthorization(Policy(Permissions.Invoices.Create));

        v1.MapGet("/sales-invoices/{id:guid}/returnable-lines", async (Guid id, IHandler<GetSalesReturnableLinesQuery, Result<IReadOnlyList<SalesReturnableLine>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetSalesReturnableLinesQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Sales returns")
            .RequireAuthorization(Policy(Permissions.Invoices.View));

        v1.MapPost("/sales-invoices/{id:guid}/price-adjustments", async (Guid id, PriceAdjustmentRequest r, IHandler<IssuePriceAdjustmentCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new IssuePriceAdjustmentCommand(id, r.InvoiceItemId, r.Amount, r.Reason, r.IssueDate), ct), created => ApiOutcome.Created($"{Prefix}/credit-notes/{created}", new CreatedResponse(created))))
            .WithTags("Credit notes")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.CreditNotes.Issue));

        v1.MapPost("/sales-invoices/{id:guid}/apply-credit", async (Guid id, AmountRequest r, IHandler<ApplyCustomerCreditCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ApplyCustomerCreditCommand(id, r.Amount), ct)))
            .WithTags("Credit notes")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.CustomerCredit.Apply));

        v1.MapGet("/sales-returns", async (SalesReturnStatus? status, Guid? invoiceId, int? page, int? pageSize, IHandler<ListSalesReturnsQuery, Result<IReadOnlyList<SalesReturnSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListSalesReturnsQuery(status, invoiceId, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Sales returns")
            .RequireAuthorization(Policy(Permissions.Invoices.View));

        v1.MapGet("/sales-returns/{id:guid}", async (Guid id, IHandler<GetSalesReturnQuery, Result<SalesReturnView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetSalesReturnQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Sales returns")
            .RequireAuthorization(Policy(Permissions.Invoices.View));

        v1.MapPost("/sales-returns", async (CreateSalesReturnRequest r, IHandler<CreateSalesReturnCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateSalesReturnCommand(r.InvoiceId, r.WarehouseId, r.ReturnDate, r.Reason, SalesReturnLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/sales-returns/{created}", new CreatedResponse(created))))
            .WithTags("Sales returns")
            .RequireAuthorization(Policy(Permissions.Returns.Create));

        v1.MapPut("/sales-returns/{id:guid}", async (Guid id, ReviseSalesReturnRequest r, IHandler<ReviseSalesReturnCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ReviseSalesReturnCommand(id, r.WarehouseId, r.ReturnDate, r.Reason, SalesReturnLines(r.Lines)), ct)))
            .WithTags("Sales returns")
            .RequireAuthorization(Policy(Permissions.Returns.Create));

        v1.MapDelete("/sales-returns/{id:guid}", async (Guid id, IHandler<DeleteSalesReturnCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new DeleteSalesReturnCommand(id), ct)))
            .WithTags("Sales returns")
            .RequireAuthorization(Policy(Permissions.Returns.Create));

        v1.MapPost("/sales-returns/{id:guid}/post", async (Guid id, IHandler<PostSalesReturnCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostSalesReturnCommand(id), ct)))
            .WithTags("Sales returns")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Returns.Post));

        v1.MapGet("/credit-notes", async (Guid? customerId, Guid? invoiceId, int? page, int? pageSize, IHandler<ListCreditNotesQuery, Result<IReadOnlyList<CreditNoteSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListCreditNotesQuery(customerId, invoiceId, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Credit notes")
            .RequireAuthorization(Policy(Permissions.CreditNotes.View));

        v1.MapGet("/credit-notes/{id:guid}", async (Guid id, IHandler<GetCreditNoteQuery, Result<CreditNoteView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetCreditNoteQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Credit notes")
            .RequireAuthorization(Policy(Permissions.CreditNotes.View));

        v1.MapGet("/customers/{id:guid}/credit", async (Guid id, IHandler<GetCustomerCreditQuery, Result<CustomerCreditView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetCustomerCreditQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Customers")
            .RequireAuthorization(Policy(Permissions.CreditNotes.View));

    }
}
