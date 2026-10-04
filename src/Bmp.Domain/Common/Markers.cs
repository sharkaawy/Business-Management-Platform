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
