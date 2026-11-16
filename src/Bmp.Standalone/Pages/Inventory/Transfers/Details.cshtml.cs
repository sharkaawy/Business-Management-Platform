using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory.Transfers;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetTransferQuery, Result<TransferView>> get,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<ReviseTransferCommand, Result> revise,
    IHandler<ApproveTransferCommand, Result> approve,
    IHandler<PostTransferCommand, Result> post,
    IHandler<CancelTransferCommand, Result> cancel,
    IHandler<ReverseTransferCommand, Result<Guid>> reverse) : BmpPageModel(permissions)
{
    public TransferView? Transfer { get; private set; }

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public DateOnly Date { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public List<LineForm> Lines { get; set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Transfer is null ? NotFound() : Page();
    }

    public Task<IActionResult> OnPostReviseAsync() => Act(async () =>
    {
        var lines = LineMapping.ToTransferLines(Lines);
        return lines.IsFailure ? lines.Error : await revise.HandleAsync(new ReviseTransferCommand(Id, Date, Notes, lines.Value), Ct);
    }, "Draft saved.", keepForm: true);

    public Task<IActionResult> OnPostApproveAsync() => Act(() => approve.HandleAsync(new ApproveTransferCommand(Id), Ct), "Approved.");

    public Task<IActionResult> OnPostPostAsync() => Act(() => post.HandleAsync(new PostTransferCommand(Id), Ct), "Posted: the stock has moved.");

    public Task<IActionResult> OnPostCancelAsync() => Act(() => cancel.HandleAsync(new CancelTransferCommand(Id), Ct), "Cancelled.");

    public async Task<IActionResult> OnPostReverseAsync()
    {
        await LoadAccessAsync();
        var reversed = await reverse.HandleAsync(new ReverseTransferCommand(Id), Ct);
        if (Show(reversed, "A reverse transfer was created as a draft."))
        {
            return RedirectToPage("Details", new { id = reversed.Value });
        }

        await LoadAsync(prefill: true);
        return Transfer is null ? NotFound() : Page();
    }

    private async Task<IActionResult> Act(Func<Task<Result>> action, string success, bool keepForm = false)
    {
        await LoadAccessAsync();
        var ok = Show(await action(), success);
        await LoadAsync(prefill: ok || !keepForm);
        return Transfer is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetTransferQuery(Id), Ct);
        Transfer = result.IsSuccess ? result.Value : null;
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: true) : [];

        if (Transfer is { Status: TransferStatus.Draft } draft)
        {
            if (prefill)
            {
                Date = draft.TransferDate;
                Notes = draft.Notes;
                Lines = LineOptions.Pad(draft.Lines.Select(l => new LineForm { Option = LineForm.Join(l.ProductId, l.UnitId), Quantity = l.Quantity }), 5);
            }
            else
            {
                Lines = LineOptions.Pad(Lines, 5);
            }
        }
    }
}
