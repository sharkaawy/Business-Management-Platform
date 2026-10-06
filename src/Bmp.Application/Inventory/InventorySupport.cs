using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Inventory;

/// <summary>TRF-1 / BRN-3: whether the signed-in member may work in a branch.</summary>
public interface IBranchAccess
{
    Task<bool> CanAccessAsync(Guid branchId, CancellationToken cancellationToken = default);
}

internal sealed class BranchAccess(IAppDbContext db, IPermissionService permissions) : IBranchAccess
{
    public async Task<bool> CanAccessAsync(Guid branchId, CancellationToken cancellationToken = default)
    {
        var access = await permissions.GetAccessAsync(cancellationToken);
        if (access is null)
        {
            return false;
        }

        var membership = await db.Set<ActivityMembership>().AsNoTracking()
            .Where(m => m.Id == access.MembershipId)
            .Select(m => new { m.BranchScope, m.IsOwner })
            .SingleOrDefaultAsync(cancellationToken);
        if (membership is null)
        {
            return false;
        }

        return membership.IsOwner
            || membership.BranchScope == BranchScope.All
            || await db.Set<ActivityMembershipBranch>().AnyAsync(b => b.MembershipId == access.MembershipId && b.BranchId == branchId, cancellationToken);
    }
}

/// <summary>A stock document line as the user sends it: the unit factor is looked up here, never trusted from the client.</summary>
public sealed record StockLineInput(Guid ProductId, Guid? LocationId, Guid UnitId, decimal Quantity, decimal? UnitCost, string? Notes);

internal static class InventorySupport
{
    /// <summary>
    /// The factor of each line's unit from the product's own unit table (MST-5), and a check that the product exists, is
    /// active and, unless <c>requireTracked</c> is off (purchase orders may list services), tracks stock (MST-3). Returns the first problem.
    /// </summary>
    public static async Task<Result<IReadOnlyDictionary<(Guid Product, Guid Unit), decimal>>> ResolveFactorsAsync(
        IAppDbContext db, IEnumerable<StockLineInput> lines, CancellationToken cancellationToken, bool requireTracked = true)
    {
        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.TrackInventory, p.Status })
            .ToListAsync(cancellationToken);

        foreach (var id in productIds)
        {
            var product = products.SingleOrDefault(p => p.Id == id);
            if (product is null)
            {
                return Error.NotFound("MST-3", "Errors.Products.NotFound");
            }

            if (requireTracked && !product.TrackInventory)
            {
                return Error.BusinessRule("MST-3", "Errors.Stock.ProductNotTracked");
            }

            if (product.Status != RecordStatus.Active)
            {
                return Error.BusinessRule("MST-3", "Errors.Stock.ProductInactive");
            }
        }

        var units = await db.Set<ProductUnit>().AsNoTracking().Where(u => productIds.Contains(u.ProductId))
            .Select(u => new { u.ProductId, u.UnitId, u.ConversionFactor })
            .ToListAsync(cancellationToken);
        var factors = new Dictionary<(Guid, Guid), decimal>();
        foreach (var line in lines)
        {
            var unit = units.SingleOrDefault(u => u.ProductId == line.ProductId && u.UnitId == line.UnitId);
            if (unit is null)
            {
                return Error.NotFound("MST-5", "Errors.Products.UnitNotFound");
            }

            factors[(line.ProductId, line.UnitId)] = unit.ConversionFactor;
        }

        return factors;
    }

    /// <summary>The document date is the calendar date in the Activity's time zone, not in UTC (a late sale belongs to its own day).</summary>
    public static async Task<DateOnly> TodayAsync(IAppDbContext db, ITenantContext tenant, IClock clock, CancellationToken cancellationToken)
    {
        var zoneId = await db.Set<Activity>().AsNoTracking().Where(a => a.Id == tenant.ActivityId).Select(a => a.TimeZone).SingleOrDefaultAsync(cancellationToken);
        var utc = clock.UtcNow;
        try
        {
            return DateOnly.FromDateTime(zoneId is null ? utc.UtcDateTime : TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.FindSystemTimeZoneById(zoneId)).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(utc.UtcDateTime);
        }
    }

    public static async Task<bool> AllowSelfApprovalAsync(IAppDbContext db, CancellationToken cancellationToken) =>
        await db.Set<ActivitySettings>().AsNoTracking().Select(s => s.AllowSelfApproval).SingleOrDefaultAsync(cancellationToken);

    /// <summary>P-4: cost fields are omitted, not just hidden, without <c>Inventory.ViewValuation</c>.</summary>
    public static async Task<bool> CanSeeCostAsync(IPermissionService permissions, CancellationToken cancellationToken) =>
        (await permissions.GetAccessAsync(cancellationToken))?.Has(Authorization.Permissions.Inventory.ViewValuation) == true;
}
