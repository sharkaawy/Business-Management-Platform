using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Catalog;

public sealed record ListUnitsQuery : IQuery<Result<IReadOnlyList<UnitView>>>;

public sealed record UnitView(Guid Id, string Code, string Name, string? NameAr, bool AllowsFraction, RecordStatus Status);

public sealed record CreateUnitCommand(string Code, string Name, string? NameAr, bool AllowsFraction) : ICommand<Result<Guid>>;

public sealed record UpdateUnitCommand(Guid Id, string Name, string? NameAr, bool AllowsFraction) : ICommand<Result>;

public sealed record SetUnitStatusCommand(Guid Id, bool Active) : ICommand<Result>;

/// <summary>ACT-2 / E-9: each Activity gets its own copy of the standard units.</summary>
internal sealed class DefaultUnitSeeder(IAppDbContext db) : IActivitySeeder
{
    private static readonly (string Code, string Name, string NameAr, bool Fraction)[] Defaults =
    [
        ("PCS", "Piece", "قطعة", false),
        ("BOX", "Box", "علبة", false),
        ("CTN", "Carton", "كرتون", false),
        ("KG", "Kilogram", "كيلوجرام", true),
        ("G", "Gram", "جرام", true),
        ("L", "Litre", "لتر", true),
        ("M", "Metre", "متر", true),
        ("HR", "Hour", "ساعة", true),
        ("SRV", "Service", "خدمة", false),
    ];

    public Task SeedAsync(Activity activity, CancellationToken cancellationToken)
    {
        foreach (var (code, name, nameAr, fraction) in Defaults)
        {
            db.Set<Unit>().Add(Unit.Create(code, name, nameAr, fraction));
        }

        return Task.CompletedTask;
    }
}

[RequiresPermission(Permissions.Products.View)]
[RequiresModule(ModuleCodes.Products)]
public sealed class ListUnitsHandler(IAppDbContext db) : IHandler<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>
{
    public async Task<Result<IReadOnlyList<UnitView>>> HandleAsync(ListUnitsQuery request, CancellationToken cancellationToken = default)
    {
        var units = await db.Set<Unit>().AsNoTracking().OrderBy(u => u.Name).ToListAsync(cancellationToken);
        IReadOnlyList<UnitView> views = [.. units.Select(u => new UnitView(u.Id, u.Code, u.Name, u.NameAr, u.AllowsFraction, u.Status))];
        return Result.Success(views);
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class CreateUnitHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateUnitCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateUnitCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateCode(request.Code) ?? BranchRules.ValidateName(request.Name);
        if (invalid is not null)
        {
            return invalid;
        }

        var code = Branch.NormalizeCode(request.Code);
        if (await db.Set<Unit>().AnyAsync(u => u.Code == code, cancellationToken))
        {
            return Error.Conflict("MST-8", "Errors.Units.CodeTaken");
        }

        var unit = Unit.Create(code, request.Name, request.NameAr, request.AllowsFraction);
        db.Set<Unit>().Add(unit);
        audit.Record("Unit.Created", nameof(Unit), unit.Id.ToString(), newValues: new { unit.Code, unit.Name });
        await db.SaveChangesAsync(cancellationToken);
        return unit.Id;
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class UpdateUnitHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateUnitCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateUnitCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (BranchRules.ValidateName(request.Name) is { } invalid)
        {
            return invalid;
        }

        var unit = await db.Set<Unit>().SingleOrDefaultAsync(u => u.Id == request.Id, cancellationToken);
        if (unit is null)
        {
            return Error.NotFound("MST-8", "Errors.Units.NotFound");
        }

        unit.Update(request.Name, request.NameAr, request.AllowsFraction);
        audit.Record("Unit.Updated", nameof(Unit), unit.Id.ToString(), newValues: new { unit.Name, unit.AllowsFraction });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class SetUnitStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetUnitStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetUnitStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var unit = await db.Set<Unit>().SingleOrDefaultAsync(u => u.Id == request.Id, cancellationToken);
        if (unit is null)
        {
            return Error.NotFound("MST-8", "Errors.Units.NotFound");
        }

        if (request.Active)
        {
            unit.Activate();
        }
        else
        {
            unit.Deactivate();
        }

        audit.Record(request.Active ? "Unit.Activated" : "Unit.Deactivated", nameof(Unit), unit.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
