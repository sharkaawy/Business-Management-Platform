namespace Bmp.Domain.Common;

/// <summary>
/// An entity owned by one Activity (GEN-1). <see cref="ActivityId"/> is set by the DbContext from the
/// tenant context when the row is added and can never change (ISO-2, D4).
/// </summary>
public abstract class TenantEntity : Entity
{
    public Guid ActivityId { get; private set; }
}
