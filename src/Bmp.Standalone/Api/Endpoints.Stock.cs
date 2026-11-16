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
    private static void MapStock(RouteGroupBuilder v1)
    {
        v1.MapGet("/stock/on-hand", async (Guid? warehouseId, Guid? productId, Guid? categoryId, string? search, bool? onlyNegative, bool? onlyBelowReorder, int? page, int? pageSize, IHandler<StockOnHandQuery, Result<IReadOnlyList<StockOnHandRow>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new StockOnHandQuery(warehouseId, productId, categoryId, search, onlyNegative ?? false, onlyBelowReorder ?? false), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Stock")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapGet("/stock/ledger", async (Guid warehouseId, Guid productId, DateOnly? from, DateOnly? to, int? skip, int? take, IHandler<StockLedgerQuery, Result<StockLedgerPage>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new StockLedgerQuery(warehouseId, productId, from, to, Math.Max(skip ?? 0, 0), Math.Clamp(take ?? 100, 1, 100)), ct), ApiOutcome.Ok))
            .WithTags("Stock")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapGet("/stock/valuation", async (Guid? warehouseId, IHandler<StockValuationQuery, Result<StockValuationReport>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new StockValuationQuery(warehouseId), ct), ApiOutcome.Ok))
            .WithTags("Stock")
            .RequireAuthorization(Policy(Permissions.Inventory.ViewValuation));

        v1.MapGet("/stock/reconciliation", async (IHandler<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ReconcileStockQuery(), ct), ApiOutcome.Ok))
            .WithTags("Stock")
            .RequireAuthorization(Policy(Permissions.Inventory.ViewValuation));

        v1.MapPost("/stock/opening-balance", async (OpeningBalanceRequest r, IHandler<PostOpeningBalanceCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostOpeningBalanceCommand(r.WarehouseId, StockLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/stock-adjustments/{created}", new CreatedResponse(created))))
            .WithTags("Stock")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Inventory.OpeningBalance));

        v1.MapGet("/stock-adjustments", async (AdjustmentStatus? status, int? page, int? pageSize, IHandler<ListAdjustmentsQuery, Result<IReadOnlyList<AdjustmentSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListAdjustmentsQuery(status, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Stock adjustments")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapGet("/stock-adjustments/{id:guid}", async (Guid id, IHandler<GetAdjustmentQuery, Result<AdjustmentView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetAdjustmentQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Stock adjustments")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapPost("/stock-adjustments", async (CreateAdjustmentRequest r, IHandler<CreateAdjustmentCommand, Result<Guid>> h, CancellationToken ct) =>
            {
                if (!Parse(r.Reason, "Reason", "ADJ-1", out AdjustmentReason reason, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new CreateAdjustmentCommand(r.WarehouseId, reason, r.ReasonNote, StockLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/stock-adjustments/{created}", new CreatedResponse(created)));
            })
            .WithTags("Stock adjustments")
            .RequireAuthorization(Policy(Permissions.Inventory.Adjust));

        v1.MapPut("/stock-adjustments/{id:guid}", async (Guid id, ReviseAdjustmentRequest r, IHandler<ReviseAdjustmentCommand, Result> h, CancellationToken ct) =>
            {
                if (!Parse(r.Reason, "Reason", "ADJ-1", out AdjustmentReason reason, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new ReviseAdjustmentCommand(id, reason, r.ReasonNote, StockLines(r.Lines)), ct));
            })
            .WithTags("Stock adjustments")
            .RequireAuthorization(Policy(Permissions.Inventory.Adjust));

        v1.MapPost("/stock-adjustments/{id:guid}/submit", async (Guid id, IHandler<SubmitAdjustmentCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SubmitAdjustmentCommand(id), ct)))
            .WithTags("Stock adjustments")
            .RequireAuthorization(Policy(Permissions.Inventory.Adjust));

        v1.MapPost("/stock-adjustments/{id:guid}/approve", async (Guid id, IHandler<ApproveAdjustmentCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ApproveAdjustmentCommand(id), ct)))
            .WithTags("Stock adjustments")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Inventory.Approve));

        v1.MapPost("/stock-adjustments/{id:guid}/reject", async (Guid id, ReasonRequest r, IHandler<RejectAdjustmentCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RejectAdjustmentCommand(id, r.Reason), ct)))
            .WithTags("Stock adjustments")
            .RequireAuthorization(Policy(Permissions.Inventory.Approve));

        v1.MapGet("/stock-counts", async (StockCountStatus? status, int? page, int? pageSize, IHandler<ListCountsQuery, Result<IReadOnlyList<CountSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListCountsQuery(status, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapGet("/stock-counts/{id:guid}", async (Guid id, IHandler<GetCountQuery, Result<CountView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetCountQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapPost("/stock-counts", async (CreateCountRequest r, IHandler<CreateCountCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateCountCommand(r.WarehouseId), ct), created => ApiOutcome.Created($"{Prefix}/stock-counts/{created}", new CreatedResponse(created))))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.Count));

        v1.MapPost("/stock-counts/{id:guid}/start", async (Guid id, IHandler<StartCountCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new StartCountCommand(id), ct)))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.Count));

        v1.MapPost("/stock-counts/{id:guid}/record", async (Guid id, RecordCountRequest r, IHandler<RecordCountCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RecordCountCommand(id, CountedLines(r.Lines)), ct)))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.Count));

        v1.MapPost("/stock-counts/{id:guid}/submit", async (Guid id, IHandler<SubmitCountCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SubmitCountCommand(id), ct)))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.Count));

        v1.MapPost("/stock-counts/{id:guid}/approve", async (Guid id, IHandler<ApproveCountCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ApproveCountCommand(id), ct)))
            .WithTags("Stock counts")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Inventory.Approve));

        v1.MapPost("/stock-counts/{id:guid}/cancel", async (Guid id, IHandler<CancelCountCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CancelCountCommand(id), ct)))
            .WithTags("Stock counts")
            .RequireAuthorization(Policy(Permissions.Inventory.Count));

        v1.MapGet("/stock-transfers", async (TransferStatus? status, int? page, int? pageSize, IHandler<ListTransfersQuery, Result<IReadOnlyList<TransferSummary>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ListTransfersQuery(status, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .WithTags("Stock transfers")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapGet("/stock-transfers/{id:guid}", async (Guid id, IHandler<GetTransferQuery, Result<TransferView>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new GetTransferQuery(id), ct), ApiOutcome.Ok))
            .WithTags("Stock transfers")
            .RequireAuthorization(Policy(Permissions.Inventory.View));

        v1.MapPost("/stock-transfers", async (CreateTransferRequest r, IHandler<CreateTransferCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateTransferCommand(r.SourceWarehouseId, r.DestinationWarehouseId, r.Date, r.Notes, TransferLines(r.Lines)), ct), created => ApiOutcome.Created($"{Prefix}/stock-transfers/{created}", new CreatedResponse(created))))
            .WithTags("Stock transfers")
            .RequireAuthorization(Policy(Permissions.Inventory.Transfer));

        v1.MapPut("/stock-transfers/{id:guid}", async (Guid id, ReviseTransferRequest r, IHandler<ReviseTransferCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ReviseTransferCommand(id, r.Date, r.Notes, TransferLines(r.Lines)), ct)))
            .WithTags("Stock transfers")
            .RequireAuthorization(Policy(Permissions.Inventory.Transfer));

        v1.MapPost("/stock-transfers/{id:guid}/approve", async (Guid id, IHandler<ApproveTransferCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ApproveTransferCommand(id), ct)))
            .WithTags("Stock transfers")
            .RequireAuthorization(Policy(Permissions.Inventory.Approve));

        v1.MapPost("/stock-transfers/{id:guid}/post", async (Guid id, IHandler<PostTransferCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new PostTransferCommand(id), ct)))
            .WithTags("Stock transfers")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Inventory.Transfer));

        v1.MapPost("/stock-transfers/{id:guid}/cancel", async (Guid id, IHandler<CancelTransferCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CancelTransferCommand(id), ct)))
            .WithTags("Stock transfers")
            .RequireAuthorization(Policy(Permissions.Inventory.Transfer));

        v1.MapPost("/stock-transfers/{id:guid}/reverse", async (Guid id, IHandler<ReverseTransferCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ReverseTransferCommand(id), ct), created => ApiOutcome.Created($"{Prefix}/stock-transfers/{created}", new CreatedResponse(created))))
            .WithTags("Stock transfers")
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Inventory.Transfer));

    }
}
