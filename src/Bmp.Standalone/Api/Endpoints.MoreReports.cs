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
    private static void MapMoreReports(RouteGroupBuilder v1)
    {
        v1.MapGet("/reports/ageing", async (AgeingKind kind, IHandler<AgeingQuery, Result<AgeingReport>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new AgeingQuery(kind), ct), ApiOutcome.Ok))
            .WithTags("Reports")
            .RequireAuthorization(Policy(Permissions.Reports.Finance));

        v1.MapGet("/reports/cash-book", async (Guid financialAccountId, DateOnly from, DateOnly to, IHandler<CashBookQuery, Result<CashBookReport>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CashBookQuery(financialAccountId, from, to), ct), ApiOutcome.Ok))
            .WithTags("Reports")
            .RequireAuthorization(Policy(Permissions.Reports.Finance));

        v1.MapGet("/reports/exempt-without-reason", async (DateOnly? from, DateOnly? to, IHandler<ExemptWithoutReasonQuery, Result<IReadOnlyList<ExemptWithoutReasonRow>>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new ExemptWithoutReasonQuery(from, to), ct), ApiOutcome.Ok))
            .WithTags("Reports")
            .RequireAuthorization(Policy(Permissions.Reports.Tax));

        v1.MapGet("/dashboard", async (IHandler<FinanceSnapshotQuery, Result<FinanceSnapshot>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new FinanceSnapshotQuery(), ct), ApiOutcome.Ok))
            .WithTags("Reports")
            .RequireAuthorization(Policy(Permissions.Dashboard.View));

    }
}
