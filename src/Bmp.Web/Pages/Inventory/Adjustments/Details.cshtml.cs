using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory.Adjustments;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetAdjustmentQuery, Result<AdjustmentView>> get,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<ReviseAdjustmentCommand, Result> revise,
    IHandler<SubmitAdjustmentCommand, Result> submit,
    IHandler<ApproveAdjustmentCommand, Result> approve,
    IHandler<RejectAdjustmentCommand, Result> reject) : BmpPageModel(permissions)
{
    public AdjustmentView? Adjustment { get; private set; }

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public AdjustmentReason Reason { get; set; }

    [BindProperty]
    public string? ReasonNote { get; set; }

    [BindProperty]
    public List<LineForm> Lines { get; set; } = [];

    [BindProperty]
    public string? RejectReason { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Adjustment is null ? NotFound() : Page();
    }

    public Task<IActionResult> OnPostReviseAsync() => Act(async () =>
    {
        var lines = LineMapping.ToStockLines(Lines);
        return lines.IsFailure ? lines.Error : await revise.HandleAsync(new ReviseAdjustmentCommand(Id, Reason, ReasonNote, lines.Value), Ct);
    }, "Draft saved.", keepForm: true);

    public Task<IActionResult> OnPostSubmitAsync() => Act(() => submit.HandleAsync(new SubmitAdjustmentCommand(Id), Ct), "Submitted for approval.");

    public Task<IActionResult> OnPostApproveAsync() => Act(() => approve.HandleAsync(new ApproveAdjustmentCommand(Id), Ct), "Approved and posted to stock.");

    public Task<IActionResult> OnPostRejectAsync() => Act(() => reject.HandleAsync(new RejectAdjustmentCommand(Id, RejectReason), Ct), "Rejected.");

    private async Task<IActionResult> Act(Func<Task<Result>> action, string success, bool keepForm = false)
    {
        await LoadAccessAsync();
        var ok = Show(await action(), success);
        await LoadAsync(prefill: ok || !keepForm);
        return Adjustment is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetAdjustmentQuery(Id), Ct);
        Adjustment = result.IsSuccess ? result.Value : null;
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: true) : [];

        if (Adjustment is { Status: AdjustmentStatus.Draft } draft)
        {
            if (prefill)
            {
                Reason = draft.Reason;
                ReasonNote = draft.ReasonNote;
                Lines = LineOptions.Pad(draft.Lines.Select(l => new LineForm
                {
                    Option = LineForm.Join(l.ProductId, l.UnitId), Quantity = l.Quantity, Cost = l.UnitCost, Notes = l.Notes,
                }), 5);
            }
            else
            {
                Lines = LineOptions.Pad(Lines, 5);
            }
        }
    }
}
