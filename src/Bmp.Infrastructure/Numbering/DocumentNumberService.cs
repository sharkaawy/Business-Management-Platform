using Bmp.Application.Abstractions;
using Bmp.Domain.Numbering;
using Bmp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Infrastructure.Numbering;

/// <summary>
/// Architecture Â§7: <c>UPDATE â€¦ WITH (UPDLOCK, ROWLOCK) â€¦ OUTPUT deleted.NextNumber</c> inside the caller's
/// transaction. Raw SQL is deliberate (and allowlisted): the counter must be read and advanced in one atomic
/// statement, which the change tracker cannot do. Every statement filters on the tenant explicitly (ISO-1).
/// </summary>
internal sealed class DocumentNumberService(
    AppDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IClock clock) : IDocumentNumbers
{
    public async Task<string> NextAsync(
        DocumentType type,
        Guid? branchId = null,
        string series = "",
        int year = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "A document number must be allocated inside the document's transaction, otherwise a rollback would not release it.");
        }

        if (year is < 0 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, "Year must be 0 or a calendar year.");
        }

        var activityId = tenant.ActivityId;
        var typeName = type.ToString();
        var now = clock.UtcNow.UtcDateTime;
        var actor = user.UserId;
        var yearValue = (short)year;
        var gapless = DocumentSequence.IsGaplessByDefault(type);

        // Create the counter on first use. No range lock (HOLDLOCK): that would block unrelated tenants while the table
        // is small. Two first-ever allocations for the same key race on the unique index instead; the loser's insert
        // fails with a duplicate key and simply moves on to the UPDATE, which waits for the winner to commit.
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO [core].[DocumentSequence]
                ([Id], [ActivityId], [BranchId], [DocumentType], [Series], [Year], [Prefix], [Padding], [NextNumber], [IsGapless], [CreatedAtUtc], [CreatedBy])
            SELECT NEWID(), {activityId}, {branchId}, {typeName}, {series}, {yearValue}, {DocumentSequence.DefaultPrefix(type)}, {DocumentSequence.DefaultPadding}, 1, {gapless}, {now}, {actor}
            WHERE NOT EXISTS (
                SELECT 1 FROM [core].[DocumentSequence] WITH (UPDLOCK)
                WHERE [ActivityId] = {activityId}
                  AND [BranchKey] = ISNULL({branchId}, '00000000-0000-0000-0000-000000000000')
                  AND [DocumentType] = {typeName} AND [Series] = {series} AND [Year] = {yearValue})
            """,
            cancellationToken);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
        }

        var rows = await db.Database.SqlQuery<Allocation>(
                $"""
                UPDATE [core].[DocumentSequence] WITH (UPDLOCK, ROWLOCK)
                SET [NextNumber] = [NextNumber] + 1, [UpdatedAtUtc] = {now}, [UpdatedBy] = {actor}
                OUTPUT deleted.[NextNumber] AS [Number], deleted.[Prefix] AS [Prefix], deleted.[Padding] AS [Padding]
                WHERE [ActivityId] = {activityId}
                  AND [BranchKey] = ISNULL({branchId}, '00000000-0000-0000-0000-000000000000')
                  AND [DocumentType] = {typeName} AND [Series] = {series} AND [Year] = {yearValue}
                """)
            .ToListAsync(cancellationToken);

        var row = rows.Single();
        return DocumentSequence.Format(row.Prefix, year, row.Padding, row.Number);
    }

    private sealed record Allocation(long Number, string Prefix, byte Padding);
}
