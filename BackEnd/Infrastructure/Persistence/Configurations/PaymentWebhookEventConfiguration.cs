using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class PaymentWebhookEventConfiguration : IEntityTypeConfiguration<PaymentWebhookEvent>
{
    public void Configure(EntityTypeBuilder<PaymentWebhookEvent> b)
    {
        b.ToTable("PaymentWebhookEvents");
        b.HasKey(e => new { e.ProviderCode, e.MerchantIdentity, e.Environment, e.EventId });
        b.Property(e => e.ProviderCode).HasMaxLength(50).IsRequired().HasColumnType("character varying(50)");
        b.Property(e => e.MerchantIdentity).HasMaxLength(200).IsRequired().HasColumnType("character varying(200)");
        b.Property(e => e.Environment).HasMaxLength(16).IsRequired().HasColumnType("character varying(16)");
        b.Property(e => e.EventId).HasMaxLength(200).IsRequired().HasColumnType("character varying(200)");
        b.Property(e => e.EventType).HasMaxLength(32).IsRequired().HasColumnType("character varying(32)");
        b.Property(e => e.ProviderPaymentId).HasMaxLength(200).HasColumnType("character varying(200)");
        b.Property(e => e.ExternalOrderId).HasMaxLength(100).HasColumnType("character varying(100)");
        b.Property(e => e.ReceivedAt).HasColumnType("timestamp with time zone");
        b.Property(e => e.NextAttemptAt).HasColumnType("timestamp with time zone");
        b.Property(e => e.ProcessedAt).HasColumnType("timestamp with time zone");
        b.HasIndex(e => new { e.ProcessedAt, e.NextAttemptAt });
    }
}
