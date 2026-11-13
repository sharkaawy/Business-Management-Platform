using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class PaymentGatewayConfiguration : IEntityTypeConfiguration<PaymentGateway>
{
    public void Configure(EntityTypeBuilder<PaymentGateway> builder)
    {
        builder.ToTable("PaymentGateway", Schemas.Platform);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasData(new { Id = PaymentGateway.ThawaniId, Code = PaymentGateway.ThawaniCode, Name = "Thawani", Status = RecordStatus.Active, SupportsRefund = true });
    }
}

internal sealed class ActivityPaymentGatewayConfiguration : IEntityTypeConfiguration<ActivityPaymentGateway>
{
    public void Configure(EntityTypeBuilder<ActivityPaymentGateway> builder)
    {
        builder.ToTable("ActivityPaymentGateway", Schemas.Finance);
        builder.Property(x => x.Mode).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.PublishableKey).HasMaxLength(200);
        builder.Property(x => x.ReturnHosts).HasMaxLength(1000);
        builder.Property(x => x.SecretKeyProtected).HasColumnType("nvarchar(max)");
        builder.Property(x => x.WebhookSecretProtected).HasColumnType("nvarchar(max)");
        builder.Ignore(x => x.IsActive);

        builder.HasIndex(x => new { x.ActivityId, x.PaymentGatewayId }).IsUnique();
        builder.HasOne<PaymentGateway>().WithMany().HasForeignKey(x => x.PaymentGatewayId);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.FinancialAccountId);
    }
}

internal sealed class OnlinePaymentTransactionConfiguration : IEntityTypeConfiguration<OnlinePaymentTransaction>
{
    public void Configure(EntityTypeBuilder<OnlinePaymentTransaction> builder)
    {
        builder.ToTable("OnlinePaymentTransaction", Schemas.Finance, t => t.HasCheckConstraint("CK_OnlinePaymentTransaction_Amount", "[Amount] > 0"));
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)");
        builder.Property(x => x.Reference).HasMaxLength(64);
        builder.Property(x => x.ProviderSessionId).HasMaxLength(100);
        builder.Property(x => x.ProviderTransactionId).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(x => x.IsOpen);

        builder.HasIndex(x => x.Reference).IsUnique(); // OPY-3: unique across all Activities, so a webhook finds its owner
        builder.HasIndex(x => new { x.PaymentGatewayId, x.ProviderTransactionId }).IsUnique().HasFilter("[ProviderTransactionId] IS NOT NULL"); // OPY-4
        builder.HasIndex(x => new { x.ActivityId, x.Status, x.ExpiresAtUtc });
        builder.HasIndex(x => new { x.ActivityId, x.InvoiceId });
        builder.HasOne<ActivityPaymentGateway>().WithMany().HasForeignKey(x => x.ActivityPaymentGatewayId);
        builder.HasOne<PaymentGateway>().WithMany().HasForeignKey(x => x.PaymentGatewayId);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.InvoiceId);
        builder.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId);
    }
}

internal sealed class OnlineRefundConfiguration : IEntityTypeConfiguration<OnlineRefund>
{
    public void Configure(EntityTypeBuilder<OnlineRefund> builder)
    {
        builder.ToTable("OnlineRefund", Schemas.Finance, t => t.HasCheckConstraint("CK_OnlineRefund_Amount", "[Amount] > 0"));
        builder.Property(x => x.ProviderRefundId).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Reason).HasMaxLength(500);

        builder.HasIndex(x => x.ProviderRefundId).IsUnique().HasFilter("[ProviderRefundId] IS NOT NULL");
        builder.HasIndex(x => new { x.ActivityId, x.OnlinePaymentTransactionId });
        builder.HasOne<OnlinePaymentTransaction>().WithMany().HasForeignKey(x => x.OnlinePaymentTransactionId);
        builder.HasOne<Payment>().WithMany().HasForeignKey(x => x.RefundPaymentId);
    }
}

internal sealed class PaymentWebhookEventConfiguration : IEntityTypeConfiguration<PaymentWebhookEvent>
{
    public void Configure(EntityTypeBuilder<PaymentWebhookEvent> builder)
    {
        builder.ToTable("PaymentWebhookEvent", Schemas.Finance);
        builder.Property(x => x.ProviderEventId).HasMaxLength(100);
        builder.Property(x => x.PayloadJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.ProcessingStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ProcessingError).HasMaxLength(1000);

        builder.HasIndex(x => new { x.PaymentGatewayId, x.ProviderEventId }).IsUnique(); // OPY-4, R24: the idempotency gate
        builder.HasIndex(x => new { x.ActivityId, x.ProcessingStatus });
        builder.HasOne<PaymentGateway>().WithMany().HasForeignKey(x => x.PaymentGatewayId);
    }
}
