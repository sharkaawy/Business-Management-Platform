using Bmp.Domain.Numbering;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

/// <summary>ERD E-5: the nullable <c>BranchId</c> takes part in the unique key through a persisted computed column.</summary>
internal sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public const string BranchKeyColumn = "BranchKey";

    public void Configure(EntityTypeBuilder<DocumentSequence> builder)
    {
        builder.ToTable("DocumentSequence", Schemas.Core, t =>
            t.HasCheckConstraint("CK_DocumentSequence_NextNumber", "[NextNumber] >= 1"));
        builder.Property(x => x.Series).HasMaxLength(20);
        builder.Property(x => x.Prefix).HasMaxLength(20);
        builder.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(32);

        builder.Property<Guid>(BranchKeyColumn)
            .HasComputedColumnSql("ISNULL([BranchId], '00000000-0000-0000-0000-000000000000')", stored: true);

        builder.HasIndex(nameof(DocumentSequence.ActivityId), BranchKeyColumn, nameof(DocumentSequence.DocumentType), nameof(DocumentSequence.Series), nameof(DocumentSequence.Year))
            .IsUnique();
    }
}
