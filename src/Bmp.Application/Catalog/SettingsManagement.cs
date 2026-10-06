using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Catalog;

public sealed record GetActivitySettingsQuery : IQuery<Result<ActivitySettingsView>>;

public sealed record ActivitySettingsView(ActivitySettingsValues Values, bool PricesIncludeTaxLocked);

/// <summary>CFG-6: the Activity's configurable defaults. Owner or <c>Settings.Manage</c>.</summary>
public sealed record UpdateActivitySettingsCommand(ActivitySettingsValues Values) : ICommand<Result>;

/// <summary>ACT-2: every Activity starts with the default settings row.</summary>
internal sealed class DefaultSettingsSeeder(IAppDbContext db) : IActivitySeeder
{
    public Task SeedAsync(Activity activity, CancellationToken cancellationToken)
    {
        db.Set<ActivitySettings>().Add(ActivitySettings.CreateDefault());
        return Task.CompletedTask;
    }
}

[RequiresPermission(Permissions.Settings.View)]
[RequiresModule(ModuleCodes.Settings)]
public sealed class GetActivitySettingsHandler(IAppDbContext db) : IHandler<GetActivitySettingsQuery, Result<ActivitySettingsView>>
{
    public async Task<Result<ActivitySettingsView>> HandleAsync(GetActivitySettingsQuery request, CancellationToken cancellationToken = default)
    {
        var settings = await db.Set<ActivitySettings>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return settings is null
            ? Error.NotFound("CFG-6", "Errors.Settings.NotFound")
            : new ActivitySettingsView(settings.Values, settings.PricesIncludeTaxLockedAtUtc is not null);
    }
}

[RequiresPermission(Permissions.Settings.Manage)]
[RequiresModule(ModuleCodes.Settings)]
public sealed class UpdateActivitySettingsHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateActivitySettingsCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateActivitySettingsCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = await db.Set<ActivitySettings>().SingleOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            return Error.NotFound("CFG-6", "Errors.Settings.NotFound");
        }

        var before = settings.Values;
        var applied = settings.Apply(request.Values);
        if (applied.IsFailure)
        {
            return applied;
        }

        audit.Record("Settings.Updated", nameof(ActivitySettings), settings.Id.ToString(), before, settings.Values);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
