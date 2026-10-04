namespace Bmp.Domain.Common;

/// <summary>
/// A broken invariant that validation should have prevented: a bug, not an expected failure.
/// Expected failures are returned as <see cref="Result"/> (AR-18).
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string message)
        : base(message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DomainException()
    {
    }
}
