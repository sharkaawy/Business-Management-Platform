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
    private static void MapPurchasing(RouteGroupBuilder v1)
    {
        v1.MapGet("/purchase-orders", async (PurchaseOrderStatus? status, Guid? supplierId, int? page, int? pageSize, IHandler<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListPurchaseOrdersQuery(status, supplierId, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.View));

        v1.MapGet("/purchase-orders/{id:guid}", async (Guid id, IHandler<GetPurchaseOrderQuery, Result<PurchaseOrderView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetPurchaseOrderQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.View));

        v1.MapPost("/purchase-orders", async (CreatePurchaseOrderRequest r, IHandler<CreatePurchaseOrderCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreatePurchaseOrderCommand(r.BranchId, r.SupplierId, r.WarehouseId, r.OrderDate, r.ExpectedDate, r.Notes, PurchaseLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/purchase-orders/{created}", new CreatedResponse(created))))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.Manage));

        v1.MapPut("/purchase-orders/{id:guid}", async (Guid id, RevisePurchaseOrderRequest r, IHandler<RevisePurchaseOrderCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RevisePurchaseOrderCommand(id, r.WarehouseId, r.OrderDate, r.ExpectedDate, r.Notes, PurchaseLines(r.Lines)), ct)))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.Manage));

        v1.MapPost("/purchase-orders/{id:guid}/approve", async (Guid id, IHandler<ApprovePurchaseOrderCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ApprovePurchaseOrderCommand(id), ct)))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.Approve));

        v1.MapPost("/purchase-orders/{id:guid}/cancel", async (Guid id, IHandler<CancelPurchaseOrderCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CancelPurchaseOrderCommand(id), ct)))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.Manage));

        v1.MapPost("/purchase-orders/{id:guid}/close", async (Guid id, IHandler<ClosePurchaseOrderCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ClosePurchaseOrderCommand(id), ct)))
            .WithTags("Purchase orders")
            .RequireAuthorization(Policy(Permissions.PurchaseOrders.Manage));

        v1.MapGet("/purchase-invoices", async (PurchaseInvoiceStatus? status, Guid? supplierId, string? search, int? page, int? pageSize, IHandler<ListPurchaseInvoicesQuery, Result<IReadOnlyList<PurchaseInvoiceSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListPurchaseInvoicesQuery(status, supplierId, search, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Purchase invoices")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.View));

        v1.MapGet("/purchase-invoices/{id:guid}", async (Guid id, IHandler<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetPurchaseInvoiceQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Purchase invoices")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.View));

        v1.MapPost("/purchase-invoices", async (CreatePurchaseInvoiceRequest r, IHandler<CreatePurchaseInvoiceCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreatePurchaseInvoiceCommand(r.BranchId, r.SupplierId, r.SupplierInvoiceNumber, r.SupplierInvoiceDate, r.InvoiceDate, r.DueDate, r.WarehouseId, r.PurchaseOrderId, r.Notes, PurchaseInvoiceLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/purchase-invoices/{created}", new CreatedResponse(created))))
            .WithTags("Purchase invoices")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.Manage));

        v1.MapPut("/purchase-invoices/{id:guid}", async (Guid id, RevisePurchaseInvoiceRequest r, IHandler<RevisePurchaseInvoiceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RevisePurchaseInvoiceCommand(id, r.SupplierInvoiceNumber, r.SupplierInvoiceDate, r.InvoiceDate, r.DueDate, r.WarehouseId, r.PurchaseOrderId, r.Notes, PurchaseInvoiceLines(r.Lines)), ct)))
            .WithTags("Purchase invoices")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.Manage));

        v1.MapDelete("/purchase-invoices/{id:guid}", async (Guid id, IHandler<DeletePurchaseInvoiceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new DeletePurchaseInvoiceCommand(id), ct)))
            .WithTags("Purchase invoices")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.Manage));

        v1.MapPost("/purchase-invoices/{id:guid}/post", async (Guid id, IHandler<PostPurchaseInvoiceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostPurchaseInvoiceCommand(id), ct)))
            .WithTags("Purchase invoices")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.Post));

        v1.MapGet("/purchase-invoices/{id:guid}/returnable-lines", async (Guid id, IHandler<GetReturnableLinesQuery, Result<IReadOnlyList<ReturnableLine>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetReturnableLinesQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Purchase returns")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.View));

        v1.MapGet("/purchase-returns", async (PurchaseReturnStatus? status, Guid? invoiceId, int? page, int? pageSize, IHandler<ListPurchaseReturnsQuery, Result<IReadOnlyList<PurchaseReturnSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListPurchaseReturnsQuery(status, invoiceId, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Purchase returns")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.View));

        v1.MapGet("/purchase-returns/{id:guid}", async (Guid id, IHandler<GetPurchaseReturnQuery, Result<PurchaseReturnView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetPurchaseReturnQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Purchase returns")
            .RequireAuthorization(Policy(Permissions.PurchaseInvoices.View));

        v1.MapPost("/purchase-returns", async (CreatePurchaseReturnRequest r, IHandler<CreatePurchaseReturnCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreatePurchaseReturnCommand(r.InvoiceId, r.WarehouseId, r.ReturnDate, r.Reason, PurchaseReturnLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/purchase-returns/{created}", new CreatedResponse(created))))
            .WithTags("Purchase returns")
            .RequireAuthorization(Policy(Permissions.PurchaseReturns.Manage));

        v1.MapPut("/purchase-returns/{id:guid}", async (Guid id, RevisePurchaseReturnRequest r, IHandler<RevisePurchaseReturnCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RevisePurchaseReturnCommand(id, r.WarehouseId, r.ReturnDate, r.Reason, PurchaseReturnLines(r.Lines)), ct)))
            .WithTags("Purchase returns")
            .RequireAuthorization(Policy(Permissions.PurchaseReturns.Manage));

        v1.MapDelete("/purchase-returns/{id:guid}", async (Guid id, IHandler<DeletePurchaseReturnCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new DeletePurchaseReturnCommand(id), ct)))
            .WithTags("Purchase returns")
            .RequireAuthorization(Policy(Permissions.PurchaseReturns.Manage));

        v1.MapPost("/purchase-returns/{id:guid}/post", async (Guid id, IHandler<PostPurchaseReturnCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostPurchaseReturnCommand(id), ct)))
            .WithTags("Purchase returns")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.PurchaseReturns.Post));

    }
}
