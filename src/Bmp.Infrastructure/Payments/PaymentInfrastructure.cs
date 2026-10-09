using Bmp.Application.Finance;
using Bmp.Domain.Finance;
using Bmp.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Infrastructure.Payments;

/// <summary>
/// OPY-1, AR-30: gateway secrets are encrypted with ASP.NET Core Data Protection. The key ring lives in the database
/// (<c>ops.DataProtectionKeys</c>) so Web, Api and Jobs share it. There is one purpose string per Activity, so a secret stored for one
/// Activity cannot be opened with another's id.
/// </summary>
internal sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private const string Purpose = "Bmp.GatewaySecret.v1";

    public string Protect(Guid activityId, string plainText)
    {
        ArgumentException.ThrowIfNullOrEmpty(plainText);
        return For(activityId).Protect(plainText);
    }

    public string Unprotect(Guid activityId, string protectedValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(protectedValue);
        return For(activityId).Unprotect(protectedValue);
    }

    private IDataProtector For(Guid activityId) => provider.CreateProtector(Purpose, activityId.ToString("N"));
}

/// <summary>AR-23: the allowlisted cross-tenant reads of the online payment flow. Each returns ids only; nothing else leaves the filter.</summary>
internal sealed class OnlineTransactionLookup(AppDbContext db) : IOnlineTransactionLookup
{
    public async Task<OnlineTransactionRef?> FindByReferenceAsync(string reference, CancellationToken cancellationToken = default)
    {
        var found = await db.Set<OnlinePaymentTransaction>().IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.Reference == reference)
            .Select(t => new OnlineTransactionRef(t.ActivityId, t.Id))
            .SingleOrDefaultAsync(cancellationToken);
        return found;
    }

    public async Task<IReadOnlyList<OnlineTransactionRef>> FindOpenExpiredAsync(DateTime utcNow, int take, CancellationToken cancellationToken = default) =>
        await db.Set<OnlinePaymentTransaction>().IgnoreQueryFilters().AsNoTracking()
            .Where(t => (t.Status == OnlinePaymentStatus.Initiated || t.Status == OnlinePaymentStatus.Pending) && t.ExpiresAtUtc <= utcNow)
            .OrderBy(t => t.ExpiresAtUtc)
            .Take(take)
            .Select(t => new OnlineTransactionRef(t.ActivityId, t.Id))
            .ToListAsync(cancellationToken);
}
