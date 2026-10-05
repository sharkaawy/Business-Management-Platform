using Bmp.Domain.Numbering;

namespace Bmp.Application.Abstractions;

/// <summary>
/// Allocates the next document number (NUM-1..4). Must be called inside the document's own transaction, as the
/// last validation step: the sequence row stays locked until commit, so a rollback releases the number and
/// gapless sequences stay gapless (INV-3, R9). Throws when no transaction is open.
/// </summary>
public interface IDocumentNumbers
{
    /// <param name="year">0 when the sequence does not reset yearly.</param>
    Task<string> NextAsync(
        DocumentType type,
        Guid? branchId = null,
        string series = "",
        int year = 0,
        CancellationToken cancellationToken = default);
}
