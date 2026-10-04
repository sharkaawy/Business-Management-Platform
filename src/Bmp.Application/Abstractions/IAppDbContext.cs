using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Abstractions;

/// <summary>EF Core access for handlers (D2: no generic repository). Tenant filtering is automatic.</summary>
public interface IAppDbContext
{
    DbSet<TEntity> Set<TEntity>()
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
