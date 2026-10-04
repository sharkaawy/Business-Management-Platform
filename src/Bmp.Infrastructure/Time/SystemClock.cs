using Bmp.Application.Abstractions;

namespace Bmp.Infrastructure.Time;

internal sealed class SystemClock : IClock
{
#pragma warning disable RS0030 // The one allowed reader of the system time (D8).
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
#pragma warning restore RS0030
}
