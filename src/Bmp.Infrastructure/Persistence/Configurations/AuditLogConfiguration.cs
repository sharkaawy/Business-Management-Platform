using Bmp.Domain.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

/// <summary>ERD §9 (E-13).</summary>
internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLog", Schemas.Audit);

        builder.HasKey(x => x.Id).IsClustered();
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.Actor).HasMaxLength(100);
        builder.Property(x => x.Action).HasMaxLength(100);
        builder.Property(x => x.EntityType).HasMaxLength(100);
        builder.Property(x => x.EntityId).HasMaxLength(64);
        builder.Property(x => x.OldValues).HasColumnType("nvarchar(max)");
        builder.Property(x => x.NewValues).HasColumnType("nvarchar(max)");
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.IpAddress).HasMaxLength(45);
        builder.Property(x => x.UserAgent).HasMaxLength(400);
        builder.Property(x => x.CorrelationId).HasMaxLength(64);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_AuditLog_OldValues_Json", "[OldValues] IS NULL OR ISJSON([OldValues]) = 1");
            t.HasCheckConstraint("CK_AuditLog_NewValues_Json", "[NewValues] IS NULL OR ISJSON([NewValues]) = 1");
        });

        builder.HasIndex(x => new { x.ActivityId, x.OccurredAtUtc }).IsDescending(false, true);
        builder.HasIndex(x => new { x.ActivityId, x.EntityType, x.EntityId });
    }
}
