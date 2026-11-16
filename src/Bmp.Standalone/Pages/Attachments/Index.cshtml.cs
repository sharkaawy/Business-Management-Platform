using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Attachments;

[RequestSizeLimit(11 * 1024 * 1024)]
public sealed class IndexModel(
    IHandler<ListAttachmentsQuery, Result<IReadOnlyList<AttachmentView>>> list,
    IHandler<UploadAttachmentCommand, Result<Guid>> upload,
    IHandler<OpenAttachmentQuery, Result<AttachmentDownload>> open,
    IHandler<DeleteAttachmentCommand, Result> delete) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public AttachmentOwnerType OwnerType { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid OwnerId { get; set; }

    public IReadOnlyList<AttachmentView> Files { get; private set; } = [];

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnGetDownloadAsync(Guid id)
    {
        var result = await open.HandleAsync(new OpenAttachmentQuery(id), HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            return result.Error.Type == ErrorType.NotFound ? NotFound() : Forbid();
        }

        // The type was checked against the file's bytes at upload; nosniff stops the browser second-guessing it.
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
    }

    public async Task<IActionResult> OnPostUploadAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return await Done(Error.Validation("ISO-5", "Errors.Validation", new Dictionary<string, string[]> { ["File"] = ["Errors.Required"] }), "");
        }

        await using var content = file.OpenReadStream();
        var result = await upload.HandleAsync(new UploadAttachmentCommand(OwnerType, OwnerId, file.FileName, file.ContentType, content), HttpContext.RequestAborted);
        return await Done(result.IsFailure ? result.Error : Result.Success(), "File uploaded.");
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        await Done(await delete.HandleAsync(new DeleteAttachmentCommand(id), HttpContext.RequestAborted), "File deleted.");

    private async Task<IActionResult> Done(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        var files = await list.HandleAsync(new ListAttachmentsQuery(OwnerType, OwnerId), HttpContext.RequestAborted);
        Files = files.IsSuccess ? files.Value : [];
        if (files.IsFailure && Message is null)
        {
            Failed = true;
            Message = files.Error.Message;
        }
    }
}
