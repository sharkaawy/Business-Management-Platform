namespace Bmp.Domain.Common;

/// <summary>Optimistic concurrency with a SQL Server <c>rowversion</c> (GEN-9, AR-28).</summary>
public interface IHasRowVersion
{
    byte[] RowVersion { get; }
}

/// <summary>A document that belongs to a branch and is filtered by the user's branch scope (BRN-4).</summary>
public interface IBranchScoped
{
    Guid BranchId { get; }
}

/// <summary>Changes to this entity are written to the audit log automatically, old and new values (AUD-2, §13.1).</summary>
#pragma warning disable CA1040 // Marker interface read by the DbContext.
public interface IAudited;
#pragma warning restore CA1040

/// <summary>The value is masked in audit entries and logs (R25).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitiveAttribute : Attribute;

/// <summary>
/// Rows that belong to a warehouse and so to its branch (BRN-6): balances and valuations. They carry no branch of their own,
/// so the branch filter reaches them through the warehouse (BRN-4).
/// </summary>
public interface IWarehouseScoped
{
    Guid WarehouseId { get; }
}
