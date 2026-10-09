using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshToken", Schemas.Identity);
        builder.Property(x => x.TokenHash).HasMaxLength(64);
        builder.Property(x => x.ReplacedByHash).HasMaxLength(64);

        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.HasIndex(x => new { x.UserId, x.RevokedAtUtc });
        builder.HasIndex(x => x.ExpiresAtUtc);
    }
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("IdempotencyRecord", Schemas.Ops);
        builder.Property(x => x.Key).HasMaxLength(100);
        builder.Property(x => x.Endpoint).HasMaxLength(200);
        builder.Property(x => x.RequestHash).HasMaxLength(64);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ResponseContentType).HasMaxLength(100);
        builder.Property(x => x.ResponseBody).HasColumnType("nvarchar(max)");

        builder.HasIndex(x => new { x.ActivityId, x.Key }).IsUnique(); // the gate
        builder.HasIndex(x => x.CreatedAtUtc);
        builder.HasOne<Activity>().WithMany().HasForeignKey(x => x.ActivityId);
    }
}
