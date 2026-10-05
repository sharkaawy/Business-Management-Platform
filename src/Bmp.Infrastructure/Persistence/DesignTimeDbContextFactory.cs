using Bmp.Application.Abstractions;
using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Tenancy;
using Bmp.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Bmp.Infrastructure.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only. Connection from <c>BMP_CONNECTION</c>, else the local development database.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    private const string LocalDevelopment = "Server=.;Database=BMP_DB;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True";

    public AppDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("BMP_CONNECTION") ?? LocalDevelopment;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connection, DependencyInjection.ConfigureSqlServer)
            .Options;

        return new AppDbContext(options, new TenantContext(), new DesignTimeUser(), new SystemClock(), new AuditBuffer(), new NoRequest());
    }

    private sealed class DesignTimeUser : ICurrentUser
    {
        public Guid UserId => Actors.SystemUserId;

        public bool IsAuthenticated => false;

        public bool IsEmailVerified => false;

        public bool IsPlatformAdmin => false;

        public string? Email => null;

        public string Actor => "system:design-time";
    }

    private sealed class NoRequest : IRequestContext
    {
        public string? IpAddress => null;

        public string? UserAgent => null;

        public string? CorrelationId => null;
    }
}
