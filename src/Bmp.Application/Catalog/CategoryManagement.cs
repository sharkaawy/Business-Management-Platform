using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Catalog;

public sealed record ListCategoriesQuery : IQuery<Result<IReadOnlyList<CategoryView>>>;

public sealed record CategoryView(Guid Id, Guid? ParentId, string? Code, string Name, string? NameAr, RecordStatus Status, int Depth, string Path);

public sealed record CreateCategoryCommand(Guid? ParentId, string? Code, string Name, string? NameAr) : ICommand<Result<Guid>>;

public sealed record UpdateCategoryCommand(Guid Id, string Name, string? NameAr, Guid? ParentId) : ICommand<Result>;

public sealed record SetCategoryStatusCommand(Guid Id, bool Active) : ICommand<Result>;

internal static class CategoryTree
{
    /// <summary>MST-7: true when <paramref name="candidateParent"/> is the category itself or one of its descendants.</summary>
    public static bool WouldCreateCycle(IReadOnlyDictionary<Guid, Guid?> parents, Guid categoryId, Guid candidateParent)
    {
        var current = (Guid?)candidateParent;
        var guard = parents.Count + 1;
        while (current is { } id && guard-- > 0)
        {
            if (id == categoryId)
            {
                return true;
            }

            current = parents.GetValueOrDefault(id);
        }

        return false;
    }
}

[RequiresPermission(Permissions.Products.View)]
[RequiresModule(ModuleCodes.Products)]
public sealed class ListCategoriesHandler(IAppDbContext db) : IHandler<ListCategoriesQuery, Result<IReadOnlyList<CategoryView>>>
{
    public async Task<Result<IReadOnlyList<CategoryView>>> HandleAsync(ListCategoriesQuery request, CancellationToken cancellationToken = default)
    {
        var all = await db.Set<Category>().AsNoTracking().ToListAsync(cancellationToken);
        var byParent = all.ToLookup(c => c.ParentId);
        var views = new List<CategoryView>();

        void Walk(Guid? parent, int depth, string path)
        {
            foreach (var category in byParent[parent].OrderBy(c => c.Name))
            {
                var here = path.Length == 0 ? category.Name : $"{path} / {category.Name}";
                views.Add(new CategoryView(category.Id, category.ParentId, category.Code, category.Name, category.NameAr, category.Status, depth, here));
                Walk(category.Id, depth + 1, here);
            }
        }

        Walk(null, 0, string.Empty);
        return Result.Success<IReadOnlyList<CategoryView>>(views);
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class CreateCategoryHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateCategoryCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateCategoryCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateName(request.Name);
        if (invalid is null && !string.IsNullOrWhiteSpace(request.Code))
        {
            invalid = BranchRules.ValidateCode(request.Code);
        }

        if (invalid is not null)
        {
            return invalid;
        }

        if (request.ParentId is { } parentId && !await db.Set<Category>().AnyAsync(c => c.Id == parentId && c.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("MST-7", "Errors.Categories.ParentNotFound");
        }

        var code = Category.NormalizeOptionalCode(request.Code);
        if (code is not null && await db.Set<Category>().AnyAsync(c => c.Code == code, cancellationToken))
        {
            return Error.Conflict("MST-7", "Errors.Categories.CodeTaken");
        }

        var category = Category.Create(request.ParentId, code, request.Name, request.NameAr);
        db.Set<Category>().Add(category);
        audit.Record("Category.Created", nameof(Category), category.Id.ToString(), newValues: new { category.Name, category.ParentId });
        await db.SaveChangesAsync(cancellationToken);
        return category.Id;
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class UpdateCategoryHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateCategoryCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateCategoryCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (BranchRules.ValidateName(request.Name) is { } invalid)
        {
            return invalid;
        }

        var category = await db.Set<Category>().SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (category is null)
        {
            return Error.NotFound("MST-7", "Errors.Categories.NotFound");
        }

        if (request.ParentId != category.ParentId && request.ParentId is { } newParent)
        {
            var parents = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken);
            if (!parents.ContainsKey(newParent))
            {
                return Error.NotFound("MST-7", "Errors.Categories.ParentNotFound");
            }

            if (CategoryTree.WouldCreateCycle(parents, category.Id, newParent))
            {
                return Error.BusinessRule("MST-7", "Errors.Categories.Cycle");
            }
        }

        category.Update(request.Name, request.NameAr);
        category.MoveUnder(request.ParentId);
        audit.Record("Category.Updated", nameof(Category), category.Id.ToString(), newValues: new { category.Name, category.ParentId });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class SetCategoryStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetCategoryStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetCategoryStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var category = await db.Set<Category>().SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (category is null)
        {
            return Error.NotFound("MST-7", "Errors.Categories.NotFound");
        }

        if (request.Active)
        {
            category.Activate();
        }
        else
        {
            // MST-7: not while active children or active products remain.
            if (await db.Set<Category>().AnyAsync(c => c.ParentId == category.Id && c.Status == RecordStatus.Active, cancellationToken))
            {
                return Error.BusinessRule("MST-7", "Errors.Categories.HasActiveChildren");
            }

            if (await db.Set<Product>().AnyAsync(p => p.CategoryId == category.Id && p.Status == RecordStatus.Active, cancellationToken))
            {
                return Error.BusinessRule("MST-7", "Errors.Categories.HasActiveProducts");
            }

            category.Deactivate();
        }

        audit.Record(request.Active ? "Category.Activated" : "Category.Deactivated", nameof(Category), category.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
