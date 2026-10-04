namespace Bmp.Application.Abstractions;

/// <summary>The only source of the current time (D8). Implemented by <c>SystemClock</c>; faked in tests.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
