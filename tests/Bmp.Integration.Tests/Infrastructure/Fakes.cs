using Bmp.Application.Abstractions;

namespace Bmp.Integration.Tests.Infrastructure;

internal sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 10, 4, 9, 30, 0, TimeSpan.Zero);
}

internal sealed class FakeUser : ICurrentUser
{
    public Guid UserId { get; set; } = Guid.NewGuid();

    public string? Email { get; set; }

    public bool IsAuthenticated { get; set; } = true;

    public bool IsEmailVerified { get; set; } = true;

    public bool IsPlatformAdmin { get; set; }

    public string Actor => $"user:{UserId}";
}

internal sealed class FakeRequest : IRequestContext
{
    public string? IpAddress => "10.0.0.7";

    public string? UserAgent => "tests";

    public string? CorrelationId => "corr-1";
}
