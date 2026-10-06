using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory.Counts;

/// <summary>One snapshot line with the quantity the counter found. Quantities are in the base unit.</summary>
public sealed class CountInput
{
    public Guid ProductId { get; set; }

    public Guid? LocationId { get; set; }

    public decimal? Counted { get; set; }
}

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetCountQuery, Result<CountView>> get,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<StartCountCommand, Result> start,
    IHandler<RecordCountCommand, Result> record,
    IHandler<SubmitCountCommand, Result> submit,
    IHandler<ApproveCountCommand, Result> approve,
    IHandler<CancelCountCommand, Result> cancel) : BmpPageModel(permissions)
{
    public CountView? Count { get; private set; }

    public IReadOnlyDictionary<Guid, string> Locations { get; private set; } = new Dictionary<Guid, string>();

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The snapshot lines, in the order shown.</summary>
    [BindProperty]
    public List<CountInput> Counted { get; set; } = [];

    /// <summary>Products found that the snapshot did not list.</summary>
    [BindProperty]
    public List<LineForm> Found { get; set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Count is null ? NotFound() : Page();
    }

    public Task<IActionResult> OnPostStartAsync() => Act(() => start.HandleAsync(new StartCountCommand(Id), Ct), "Count started: the system quantities are recorded.");

    public Task<IActionResult> OnPostSaveAsync() => Act(SaveAsync, "Counts saved.", keepForm: true);

    public Task<IActionResult> OnPostSubmitAsync() => Act(async () =>
    {
        var saved = await SaveAsync();
        return saved.IsFailure ? saved : await submit.HandleAsync(new SubmitCountCommand(Id), Ct);
    }, "Submitted for approval.");

    public Task<IActionResult> OnPostApproveAsync() => Act(() => approve.HandleAsync(new ApproveCountCommand(Id), Ct), "Approved: the differences were posted.");

    public Task<IActionResult> OnPostCancelAsync() => Act(() => cancel.HandleAsync(new CancelCountCommand(Id), Ct), "Cancelled.");

    private async Task<Result> SaveAsync()
    {
        var lines = Counted.Where(c => c.Counted is not null).Select(c => new CountedLine(c.ProductId, c.LocationId, c.Counted!.Value)).ToList();
        foreach (var row in Found.Where(f => !f.IsBlank))
        {
            if (!row.TryParse(out var product, out _) || row.Quantity is null)
            {
                return Error.Validation("UI-1", "Errors.Validation", new Dictionary<string, string[]> { ["Found"] = ["Choose a product and enter the quantity found."] });
            }

            lines.Add(new CountedLine(product, null, row.Quantity.Value));
        }

        return lines.Count == 0 ? Result.Success() : await record.HandleAsync(new RecordCountCommand(Id, lines), Ct);
    }

    private async Task<IActionResult> Act(Func<Task<Result>> action, string success, bool keepForm = false)
    {
        await LoadAccessAsync();
        var ok = Show(await action(), success);
        await LoadAsync(prefill: ok || !keepForm);
        return Count is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetCountQuery(Id), Ct);
        Count = result.IsSuccess ? result.Value : null;

        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Locations = warehouses.IsSuccess
            ? warehouses.Value.SelectMany(w => w.Locations).ToDictionary(l => l.Id, l => l.Code)
            : new Dictionary<Guid, string>();
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: true) : [];

        if (Count is { Status: StockCountStatus.InProgress } open)
        {
            if (prefill)
            {
                Counted = [.. open.Lines.Select(l => new CountInput { ProductId = l.ProductId, LocationId = l.LocationId, Counted = l.Counted })];
            }

            Found = LineOptions.Pad(prefill ? null : Found, 3);
        }
    }
}
