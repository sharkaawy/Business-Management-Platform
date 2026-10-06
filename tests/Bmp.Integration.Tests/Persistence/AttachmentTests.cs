using System.Security.Cryptography;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ISO-5 (per-Activity storage, served after a check), PLN-8 (MAX_STORAGE): attachments.</summary>
public sealed class AttachmentTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly byte[] Pdf = [.. "%PDF-1.4 test"u8];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task An_uploaded_file_is_listed_hashed_and_served_back_unchanged()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);

        var id = (await Upload(activity, owner, product, "spec.pdf", "application/pdf", Pdf)).Value;

        var list = (await Call<ListAttachmentsQuery, Result<IReadOnlyList<AttachmentView>>>(activity, owner, new ListAttachmentsQuery(AttachmentOwnerType.Product, product))).Value;
        list.Single().ShouldBe(list.Single() with { Id = id, FileName = "spec.pdf", ContentType = "application/pdf", SizeBytes = Pdf.Length });

        await using var db = fixture.Create(activity).Db;
        var row = await db.Set<Attachment>().SingleAsync(a => a.Id == id);
        row.Sha256.ShouldBe(SHA256.HashData(Pdf));
        row.StoragePath.ShouldStartWith(activity.ToString("N") + "/"); // per-Activity path

        var download = (await Call<OpenAttachmentQuery, Result<AttachmentDownload>>(activity, owner, new OpenAttachmentQuery(id))).Value;
        using var content = new MemoryStream();
        await download.Content.CopyToAsync(content);
        await download.Content.DisposeAsync();
        content.ToArray().ShouldBe(Pdf);
    }

    [Fact]
    public async Task Only_documents_and_images_are_accepted_and_the_bytes_must_match_the_declared_type()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);

        (await Upload(activity, owner, product, "a.png", "image/png", Png)).IsSuccess.ShouldBeTrue();
        (await Upload(activity, owner, product, "run.exe", "application/octet-stream", [0x4D, 0x5A, 1, 2])).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Upload(activity, owner, product, "fake.pdf", "application/pdf", [.. "<script>alert(1)</script>"u8])).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Upload(activity, owner, product, "lie.png", "image/png", Pdf)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Upload(activity, owner, product, "empty.pdf", "application/pdf", [])).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task Files_over_ten_megabytes_are_rejected()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);
        var big = new byte[(10 * 1024 * 1024) + 1];
        Pdf.CopyTo(big, 0);

        (await Upload(activity, owner, product, "big.pdf", "application/pdf", big)).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task File_names_are_stripped_of_paths_and_unsafe_characters()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);

        var id = (await Upload(activity, owner, product, @"..\..\etc/pass""wd<1>.pdf", "application/pdf", Pdf)).Value;

        await using var db = fixture.Create(activity).Db;
        (await db.Set<Attachment>().SingleAsync(a => a.Id == id)).FileName.ShouldBe("passwd1.pdf");
        (await Upload(activity, owner, product, "///", "application/pdf", Pdf)).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task The_owner_must_exist_in_the_same_Activity()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var foreign = await NewProduct(other, otherOwner);

        (await Upload(activity, owner, foreign, "x.pdf", "application/pdf", Pdf)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Upload(activity, owner, Guid.NewGuid(), "x.pdf", "application/pdf", Pdf)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task One_Activity_cannot_open_or_delete_another_Activitys_file()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var foreign = (await Upload(other, otherOwner, await NewProduct(other, otherOwner), "x.pdf", "application/pdf", Pdf)).Value;

        (await Call<OpenAttachmentQuery, Result<AttachmentDownload>>(activity, owner, new OpenAttachmentQuery(foreign))).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Call<DeleteAttachmentCommand, Result>(activity, owner, new DeleteAttachmentCommand(foreign))).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Access_follows_the_owners_permissions()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);
        var id = (await Upload(activity, owner, product, "x.pdf", "application/pdf", Pdf)).Value;
        var sales = await AddMember(activity, SystemRoles.Sales); // Products.View only

        (await Call<ListAttachmentsQuery, Result<IReadOnlyList<AttachmentView>>>(activity, sales, new ListAttachmentsQuery(AttachmentOwnerType.Product, product))).IsSuccess.ShouldBeTrue();
        var opened = await Call<OpenAttachmentQuery, Result<AttachmentDownload>>(activity, sales, new OpenAttachmentQuery(id));
        opened.IsSuccess.ShouldBeTrue();
        await opened.Value.Content.DisposeAsync();
        (await Upload(activity, sales, product, "y.pdf", "application/pdf", Pdf)).Error!.Code.ShouldBe("ROL-6");
        (await Call<DeleteAttachmentCommand, Result>(activity, sales, new DeleteAttachmentCommand(id))).Error!.Code.ShouldBe("ROL-6");

        var cashier = await AddMember(activity, SystemRoles.Cashier); // no Suppliers permissions at all
        var supplier = (await Call<CreateSupplierCommand, Result<Guid>>(activity, owner, new CreateSupplierCommand(new PartyInput("S1", "Sup", null, null, null, null, null, null, null, null), null))).Value;
        (await Call<ListAttachmentsQuery, Result<IReadOnlyList<AttachmentView>>>(activity, cashier, new ListAttachmentsQuery(AttachmentOwnerType.Supplier, supplier))).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task Deleting_removes_the_row_and_the_stored_file()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);
        var id = (await Upload(activity, owner, product, "x.pdf", "application/pdf", Pdf)).Value;

        (await Call<DeleteAttachmentCommand, Result>(activity, owner, new DeleteAttachmentCommand(id))).IsSuccess.ShouldBeTrue();

        (await Call<OpenAttachmentQuery, Result<AttachmentDownload>>(activity, owner, new OpenAttachmentQuery(id))).Error!.Type.ShouldBe(ErrorType.NotFound);
        Directory.EnumerateFiles(Path.Combine(HostHarness.StorageRoot, activity.ToString("N"))).ShouldBeEmpty();
    }

    [Fact]
    public async Task Storage_is_capped_by_MAX_STORAGE_in_megabytes()
    {
        var (activity, owner) = await NewActivity();
        var product = await NewProduct(activity, owner);
        await Override(activity, LimitKeys.MaxStorage, 1); // 1 MB

        var first = (await Upload(activity, owner, product, "a.pdf", "application/pdf", Pdf)).Value; // rounds up to 1 MB used
        (await Upload(activity, owner, product, "b.pdf", "application/pdf", Pdf)).Error!.Code.ShouldBe("PLN-8");

        await Call<DeleteAttachmentCommand, Result>(activity, owner, new DeleteAttachmentCommand(first));
        (await Upload(activity, owner, product, "b.pdf", "application/pdf", Pdf)).IsSuccess.ShouldBeTrue();
    }

    private Task<Result<Guid>> Upload(Guid activity, Guid user, Guid productId, string name, string type, byte[] content) =>
        Call<UploadAttachmentCommand, Result<Guid>>(activity, user, new UploadAttachmentCommand(AttachmentOwnerType.Product, productId, name, type, new MemoryStream(content)));

    private async Task<Guid> NewProduct(Guid activity, Guid user)
    {
        var pcs = (await Call<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(activity, user, new ListUnitsQuery())).Value.Single(u => u.Code == "PCS").Id;
        var input = new ProductInput(null, "Thing", null, ProductType.Goods, null, pcs, null, false, null);
        return (await Call<CreateProductCommand, Result<Guid>>(activity, user, new CreateProductCommand(input, null, null, null))).Value;
    }

    private async Task Override(Guid activity, string key, long value) =>
        (await _host.Run<Bmp.Application.Subscriptions.SetLimitOverrideCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.SetLimitOverrideCommand(activity, key, value, "Test room", null), platformAdmin: true))
        .IsSuccess.ShouldBeTrue();

    private Task<TResult> Call<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("File Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
