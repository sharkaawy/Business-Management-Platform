using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Querying;
using Bmp.Application.Reports;
using Bmp.Application.Sales;
using Bmp.Contracts;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Bmp.Domain.Sales;

namespace Bmp.Api;

/// <summary>
/// The v1 surface (Architecture §8). Each endpoint maps a request to one command or query and the result to a problem or a body: no rule lives here.
/// Every endpoint carries the permission policy of the handler it calls (defence in depth; the handler checks again), or is explicitly anonymous.
/// </summary>
internal static partial class Endpoints
{
    public const string Prefix = "/api/v1";

    public static void MapApiV1(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup(Prefix);
        MapAuth(v1);
        MapMe(v1);
        MapCatalogue(v1);
        MapSales(v1);
        MapPayments(v1);
        MapReports(v1);
        MapReference(v1);
        MapSalesDocuments(v1);
        MapFinance(v1);
        MapPurchasing(v1);
        MapStock(v1);
        MapMoreReports(v1);
        MapCatalogueManagement(v1);
    }

    private static string Policy(string permission) => PolicyNames.Permission(permission);

    private static PageRequest PageOf(int? page, int? pageSize) => new(page ?? 1, pageSize ?? 25);

    /// <summary>
    /// A list as a page. A handler asked for a page (B-19) answers with <see cref="PagedList{T}"/>, already cut in SQL, and the envelope only reads its
    /// numbers. A list that was not (the small reference lists) is cut here.
    /// </summary>
    private static PagedResponse<T> Paged<T>(IReadOnlyList<T> all, PageRequest page) =>
        all is PagedList<T> cut
            ? new([.. cut], cut.Page, cut.PageSize, cut.TotalCount, cut.TotalCount == 0 ? 0 : (int)Math.Ceiling(cut.TotalCount / (double)cut.PageSize), cut.Page * cut.PageSize < cut.TotalCount)
            : new([.. all.Skip((page.Page - 1) * page.PageSize).Take(page.PageSize)], page.Page, page.PageSize, all.Count, all.Count == 0 ? 0 : (int)Math.Ceiling(all.Count / (double)page.PageSize), page.Page * page.PageSize < all.Count);

    // ---- Authentication -----------------------------------------------------------------------------------------------

    private static void MapAuth(RouteGroupBuilder v1)
    {
        var auth = v1.MapGroup("/auth").AllowAnonymous().RequireRateLimiting(ApiSetup.AuthPolicy).WithTags("Auth");

        auth.MapPost("/token", async (SignInRequest request, HttpContext http, ITokenService tokens, CancellationToken ct) =>
        {
            http.Items[Actors.SystemRequestItem] = true; // the refresh token is written before anyone is signed in
            return ApiOutcome.From(await tokens.SignInAsync(request.Email, request.Password, request.BusinessId, ct), Token);
        });

        auth.MapPost("/refresh", async (RefreshRequest request, HttpContext http, ITokenService tokens, CancellationToken ct) =>
        {
            http.Items[Actors.SystemRequestItem] = true;
            return ApiOutcome.From(await tokens.RefreshAsync(request.RefreshToken, request.BusinessId, ct), Token);
        });

        auth.MapPost("/logout", async (LogoutRequest request, HttpContext http, ITokenService tokens, CancellationToken ct) =>
        {
            http.Items[Actors.SystemRequestItem] = true;
            await tokens.RevokeAsync(request.RefreshToken, ct);
            return ApiOutcome.NoContent();
        });
    }

    private static ApiOutcome Token(TokenPair pair) =>
        ApiOutcome.Ok(new TokenResponse(pair.AccessToken, pair.AccessTokenExpiresAtUtc, pair.RefreshToken, pair.RefreshTokenExpiresAtUtc, pair.ActivityId));

    private static void MapMe(RouteGroupBuilder v1)
    {
        var me = v1.MapGroup("/me").RequireAuthorization().WithTags("Me");

        me.MapGet(string.Empty, (ICurrentUser user, ITenantContext tenant) =>
            ApiOutcome.Ok(new { userId = user.UserId, email = user.Email, businessId = tenant.HasTenant ? tenant.ActivityId : (Guid?)null }));
        me.MapGet("/activities", async (IAccountService accounts, CancellationToken ct) => ApiOutcome.Ok(await accounts.MyActivitiesAsync(ct)));
    }

    // ---- Catalogue ----------------------------------------------------------------------------------------------------

    private static void MapCatalogue(RouteGroupBuilder v1)
    {
        var customers = v1.MapGroup("/customers").WithTags("Customers");
        customers.MapGet(string.Empty, async (string? search, int? page, int? pageSize, IHandler<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new ListCustomersQuery(search, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .RequireAuthorization(Policy(Permissions.Customers.View));

        var products = v1.MapGroup("/products").WithTags("Products");
        products.MapGet(string.Empty, async (string? search, int? page, int? pageSize, IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new ListProductsQuery(search, null, null, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .RequireAuthorization(Policy(Permissions.Products.View));
        products.MapGet("/{id:guid}", async (Guid id, IHandler<GetProductQuery, Result<ProductView>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new GetProductQuery(id), ct), ApiOutcome.Ok))
            .RequireAuthorization(Policy(Permissions.Products.View));
    }

    // ---- Sales --------------------------------------------------------------------------------------------------------

    private static void MapSales(RouteGroupBuilder v1)
    {
        var invoices = v1.MapGroup("/sales-invoices").WithTags("Sales invoices");

        invoices.MapGet(string.Empty, async (
                SalesInvoiceStatus? status, Guid? customerId, string? search, int? page, int? pageSize,
                IHandler<ListSalesInvoicesQuery, Result<IReadOnlyList<SalesInvoiceSummary>>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new ListSalesInvoicesQuery(status, customerId, search, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .RequireAuthorization(Policy(Permissions.Invoices.View));

        invoices.MapGet("/{id:guid}", async (Guid id, IHandler<GetSalesInvoiceQuery, Result<SalesInvoiceView>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new GetSalesInvoiceQuery(id), ct), ApiOutcome.Ok))
            .RequireAuthorization(Policy(Permissions.Invoices.View));

        invoices.MapPost(string.Empty, async (CreateSalesInvoiceRequest request, IHandler<CreateSalesInvoiceCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                var lines = (request.Lines ?? []).Select(l => new SalesInvoiceLine(l.ProductId, l.Description, l.UnitId, l.Quantity, l.UnitPrice, l.DiscountAmount, l.TaxId, l.WarehouseId, l.TaxExemptionReasonId)).ToList();
                var result = await handler.HandleAsync(new CreateSalesInvoiceCommand(request.BranchId, request.CustomerId, request.InvoiceDate, request.DueDate, request.WarehouseId, request.Notes, lines), ct);
                return ApiOutcome.From(result, id => ApiOutcome.Created($"{Prefix}/sales-invoices/{id}", new CreatedResponse(id)));
            })
            .RequireAuthorization(Policy(Permissions.Invoices.Create));

        // Issuing numbers the invoice, fixes its tax and takes the stock out: it must never happen twice for one click (Idempotency-Key).
        invoices.MapPost("/{id:guid}/issue", async (Guid id, IHandler<IssueSalesInvoiceCommand, Result> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new IssueSalesInvoiceCommand(id), ct)))
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Invoices.Issue));
    }

    // ---- Payments -----------------------------------------------------------------------------------------------------

    private static void MapPayments(RouteGroupBuilder v1)
    {
        var payments = v1.MapGroup("/payments").WithTags("Payments");

        payments.MapGet(string.Empty, async (
                PaymentPartyType? partyType, Guid? partyId, bool? onlyUnallocated, int? page, int? pageSize,
                IHandler<ListPaymentsQuery, Result<IReadOnlyList<PaymentSummary>>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new ListPaymentsQuery(partyType, partyId, onlyUnallocated ?? false, PageOf(page, pageSize)), ct), list => ApiOutcome.Ok(Paged(list, PageOf(page, pageSize)))))
            .RequireAuthorization(Policy(Permissions.Payments.View));

        payments.MapGet("/{id:guid}", async (Guid id, IHandler<GetPaymentQuery, Result<PaymentView>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new GetPaymentQuery(id), ct), ApiOutcome.Ok))
            .RequireAuthorization(Policy(Permissions.Payments.View));

        payments.MapPost("/receipts", async (ReceivePaymentRequest request, IHandler<ReceivePaymentCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                if (!Method(request.Method, out var method, out var problem))
                {
                    return problem!;
                }

                var result = await handler.HandleAsync(
                    new ReceivePaymentCommand(request.CustomerId, request.BranchId, request.FinancialAccountId, method, request.Amount, request.PaymentDate, request.Reference,
                        request.ChequeNumber, request.ChequeDueDate, request.Notes, Allocations(request.Allocations)), ct);
                return ApiOutcome.From(result, id => ApiOutcome.Created($"{Prefix}/payments/{id}", new CreatedResponse(id)));
            })
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Payments.Receive));

        payments.MapPost("/disbursements", async (DisbursePaymentRequest request, IHandler<DisbursePaymentCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                if (!Method(request.Method, out var method, out var problem))
                {
                    return problem!;
                }

                var result = await handler.HandleAsync(
                    new DisbursePaymentCommand(request.SupplierId, request.BranchId, request.FinancialAccountId, method, request.Amount, request.PaymentDate, request.Reference,
                        request.ChequeNumber, request.ChequeDueDate, request.Notes, Allocations(request.Allocations)), ct);
                return ApiOutcome.From(result, id => ApiOutcome.Created($"{Prefix}/payments/{id}", new CreatedResponse(id)));
            })
            .AddEndpointFilter<IdempotencyFilter>()
            .RequireAuthorization(Policy(Permissions.Payments.Disburse));
    }

    private static IReadOnlyList<AllocationInput>? Allocations(IReadOnlyList<AllocationRequest>? requested) =>
        requested?.Select(a => new AllocationInput(a.InvoiceId, a.Amount)).ToList();

    private static bool Method(string? text, out PaymentMethodKind method, out ApiOutcome? problem)
    {
        if (Enum.TryParse(text, ignoreCase: true, out method) && Enum.IsDefined(method))
        {
            problem = null;
            return true;
        }

        problem = ApiOutcome.Fail(Error.Validation("PAY-1", "Errors.Validation", new Dictionary<string, string[]> { ["Method"] = ["Errors.Payments.MethodInvalid"] }));
        return false;
    }

    // ---- Reports ------------------------------------------------------------------------------------------------------

    private static void MapReports(RouteGroupBuilder v1)
    {
        var reports = v1.MapGroup("/reports").WithTags("Reports");

        reports.MapGet("/tax", async (DateOnly from, DateOnly to, Guid? branchId, IHandler<TaxReportQuery, Result<TaxReport>> handler, CancellationToken ct) =>
                ApiOutcome.From(await handler.HandleAsync(new TaxReportQuery(from, to, branchId), ct), ApiOutcome.Ok))
            .RequireAuthorization(Policy(Permissions.Reports.Tax));
    }
}
