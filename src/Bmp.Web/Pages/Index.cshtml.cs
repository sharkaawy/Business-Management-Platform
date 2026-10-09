using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Reports;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Domain.Purchasing;

namespace Bmp.Web.Pages;

/// <summary>One figure on the dashboard. A tile that could not be worked out (module off, no permission) is simply absent.</summary>
public sealed record Tile(string Label, string Value, string Icon, string Tone, string Page, Dictionary<string, string>? Route = null, string? Suffix = null);

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<StockValuationQuery, Result<StockValuationReport>> valuation,
    IHandler<StockOnHandQuery, Result<IReadOnlyList<StockOnHandRow>>> onHand,
    IHandler<ListAdjustmentsQuery, Result<IReadOnlyList<AdjustmentSummary>>> adjustments,
    IHandler<ListTransfersQuery, Result<IReadOnlyList<TransferSummary>>> transfers,
    IHandler<ListCountsQuery, Result<IReadOnlyList<CountSummary>>> counts,
    IHandler<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>> orders,
    IHandler<FinanceSnapshotQuery, Result<FinanceSnapshot>> finance) : BmpPageModel(permissions)
{
    public List<Tile> Tiles { get; } = [];

    /// <summary>Documents waiting for this member to approve them.</summary>
    public List<Tile> Approvals { get; } = [];

    public bool InActivity { get; private set; }

    public bool SignedIn => User.Identity?.IsAuthenticated == true;

    public async Task OnGetAsync()
    {
        InActivity = SignedIn && User.HasClaim(c => c.Type == BmpClaims.ActivityId);
        if (!InActivity)
        {
            return;
        }

        await LoadAccessAsync();

        if (Can(Permissions.Dashboard.View) && await finance.HandleAsync(new FinanceSnapshotQuery(), Ct) is { IsSuccess: true } money)
        {
            var m = money.Value;
            Tiles.Add(new Tile("Sales this month", m.MonthSales.ToString("N3"), "bi-graph-up-arrow", "", "/Sales/Invoices/Index", Suffix: $" ({m.MonthInvoices})"));
            Tiles.Add(new Tile("Owed by customers", m.Receivables.ToString("N3"), "bi-hourglass-split", m.OverdueInvoices > 0 ? "warn" : "", "/Finance/Reports/Ageing"));
            if (m.OverdueInvoices > 0)
            {
                Tiles.Add(new Tile("Overdue invoices", m.OverdueReceivables.ToString("N3"), "bi-exclamation-triangle", "bad", "/Finance/Reports/Ageing", Suffix: $" ({m.OverdueInvoices})"));
            }

            Tiles.Add(new Tile("Owed to suppliers", m.Payables.ToString("N3"), "bi-receipt", "", "/Finance/Reports/Ageing", Route("kind", "payables")));
            Tiles.Add(new Tile("Cash and bank", (m.CashBalance + m.BankBalance).ToString("N3"), "bi-bank", "", "/Finance/Accounts/Index"));
            if (m.PendingOnlinePayments > 0)
            {
                Tiles.Add(new Tile("Online payments waiting", m.PendingOnlinePayments.ToString(), "bi-credit-card", "warn", "/Sales/Invoices/Index"));
            }
        }

        if (Can(Permissions.Inventory.ViewValuation) && await valuation.HandleAsync(new StockValuationQuery(), Ct) is { IsSuccess: true } worth)
        {
            Tiles.Add(new Tile("Stock value", worth.Value.TotalValue.ToString("N3"), "bi-cash-stack", "", "/Inventory/Valuation"));
        }

        if (Can(Permissions.Inventory.View))
        {
            if (await onHand.HandleAsync(new StockOnHandQuery(OnlyBelowReorder: true), Ct) is { IsSuccess: true } low)
            {
                Tiles.Add(new Tile("Below reorder level", low.Value.Count.ToString(), "bi-exclamation-triangle", low.Value.Count > 0 ? "warn" : "", "/Inventory/OnHand", Route("onlyBelowReorder", "true")));
            }

            if (await onHand.HandleAsync(new StockOnHandQuery(OnlyNegative: true), Ct) is { IsSuccess: true } negative && negative.Value.Count > 0)
            {
                Tiles.Add(new Tile("Negative balances", negative.Value.Count.ToString(), "bi-exclamation-octagon", "bad", "/Inventory/OnHand", Route("onlyNegative", "true")));
            }
        }

        if (Can(Permissions.PurchaseOrders.View)
            && await orders.HandleAsync(new ListPurchaseOrdersQuery(), Ct) is { IsSuccess: true } all)
        {
            var open = all.Value.Count(o => o.Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.PartiallyReceived);
            Tiles.Add(new Tile("Open purchase orders", open.ToString(), "bi-cart-check", "info", "/Purchasing/Orders/Index", Route("status", PurchaseOrderStatus.Approved)));

            if (Can(Permissions.PurchaseOrders.Approve))
            {
                AddApproval("Purchase orders", all.Value.Count(o => o.Status == PurchaseOrderStatus.Draft), "bi-cart", "/Purchasing/Orders/Index", Route("status", PurchaseOrderStatus.Draft));
            }
        }

        if (Can(Permissions.Inventory.Approve))
        {
            if (await adjustments.HandleAsync(new ListAdjustmentsQuery(AdjustmentStatus.Submitted), Ct) is { IsSuccess: true } adj)
            {
                AddApproval("Adjustments", adj.Value.Count, "bi-sliders", "/Inventory/Adjustments/Index", Route("status", AdjustmentStatus.Submitted));
            }

            if (await transfers.HandleAsync(new ListTransfersQuery(TransferStatus.Draft), Ct) is { IsSuccess: true } trf)
            {
                AddApproval("Transfers", trf.Value.Count, "bi-arrow-left-right", "/Inventory/Transfers/Index", Route("status", TransferStatus.Draft));
            }

            if (await counts.HandleAsync(new ListCountsQuery(StockCountStatus.Submitted), Ct) is { IsSuccess: true } cnt)
            {
                AddApproval("Counts", cnt.Value.Count, "bi-ui-checks", "/Inventory/Counts/Index", Route("status", StockCountStatus.Submitted));
            }
        }
    }

    private static Dictionary<string, string> Route(string key, object value) => new() { [key] = value.ToString()! };

    private void AddApproval(string label, int count, string icon, string page, Dictionary<string, string> route)
    {
        if (count > 0)
        {
            Approvals.Add(new Tile(label, count.ToString(), icon, "warn", page, route));
        }
    }
}
