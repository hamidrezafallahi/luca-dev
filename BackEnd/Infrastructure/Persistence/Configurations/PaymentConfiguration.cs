using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations
{
    public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
    {
        public void Configure(EntityTypeBuilder<Payment> builder)
        {
            builder.HasKey(p => p.Id);
            builder.Property(p => p.Id).ValueGeneratedOnAdd();

            // ================= Amount =================
            builder.Property(p => p.Amount)
                   .HasColumnType("decimal(18,2)")
                   .IsRequired();

            // ================= PaymentDate =================
            builder.Property(p => p.PaymentDate)
                   .IsRequired();

            // ================= Status Enum =================
            builder.Property(p => p.Status)
                   .HasConversion<int>()
                   .IsRequired();

            // ================= TransactionId =================
            builder.Property(p => p.TransactionId)
                   .HasMaxLength(200);
            builder.Property(p => p.GatewayAuthority).HasMaxLength(200);
            builder.Property(p => p.GatewayReference).HasMaxLength(200);
            builder.HasIndex(p => p.GatewayAuthority).IsUnique();
            builder.HasIndex(p => p.GatewayReference).IsUnique();

            builder.Property(p => p.ProviderCode).HasMaxLength(50).HasColumnType("character varying(50)");
            builder.Property(p => p.MerchantIdentity).HasMaxLength(200).HasColumnType("character varying(200)");
            builder.Property(p => p.ProviderEnvironment).HasMaxLength(16).HasColumnType("character varying(16)");
            builder.Property(p => p.ExternalOrderId).HasMaxLength(100).HasColumnType("character varying(100)");
            builder.Property(p => p.ProviderPaymentId).HasMaxLength(200).HasColumnType("character varying(200)");
            builder.Property(p => p.ProviderPaymentUrl).HasMaxLength(500).HasColumnType("character varying(500)");
            builder.Property(p => p.RequestedFeePayer).HasMaxLength(16).HasColumnType("character varying(16)");
            builder.Property(p => p.ActualPayableAmount).HasColumnType("decimal(18,2)");
            builder.Property(p => p.ProviderFee).HasColumnType("decimal(18,2)");
            builder.Property(p => p.UniqueAmountAdjustment).HasColumnType("decimal(18,2)");
            builder.Property(p => p.ProviderCreatedAt).HasColumnType("timestamp with time zone");
            builder.Property(p => p.ProviderExpiresAt).HasColumnType("timestamp with time zone");
            builder.Property(p => p.ProviderPaidAt).HasColumnType("timestamp with time zone");
            builder.Property(p => p.ProviderVerifiedAt).HasColumnType("timestamp with time zone");
            builder.Property(p => p.ConfirmationSource).HasMaxLength(32).HasColumnType("character varying(32)");
            builder.Property(p => p.ReconciliationState).HasColumnType("integer");
            builder.Property(p => p.LastReconciledAt).HasColumnType("timestamp with time zone");
            builder.HasIndex(p => new { p.ProviderCode, p.MerchantIdentity, p.ProviderEnvironment, p.ExternalOrderId }).IsUnique().HasDatabaseName("IX_Payment_ProviderExternalOrder");
            builder.HasIndex(p => new { p.ProviderCode, p.MerchantIdentity, p.ProviderEnvironment, p.ProviderPaymentId }).IsUnique().HasDatabaseName("IX_Payment_ProviderPaymentId");
            builder.ToTable("Payment", t =>
            {
                t.HasCheckConstraint("CK_Payment_ProviderBinding", "(\"ProviderCode\" IS NULL AND \"MerchantIdentity\" IS NULL AND \"ProviderEnvironment\" IS NULL AND \"ExternalOrderId\" IS NULL AND \"RequestedFeePayer\" IS NULL AND \"ReconciliationState\" IS NULL AND \"ProviderPaymentId\" IS NULL AND \"ProviderPaymentUrl\" IS NULL AND \"ActualPayableAmount\" IS NULL AND \"ProviderFee\" IS NULL AND \"UniqueAmountAdjustment\" IS NULL AND \"ProviderCreatedAt\" IS NULL AND \"ProviderExpiresAt\" IS NULL AND \"ProviderPaidAt\" IS NULL AND \"ProviderVerifiedAt\" IS NULL AND \"ConfirmationSource\" IS NULL) OR (\"ProviderCode\" IS NOT NULL AND \"MerchantIdentity\" IS NOT NULL AND \"ProviderEnvironment\" IS NOT NULL AND \"ExternalOrderId\" IS NOT NULL AND \"RequestedFeePayer\" IS NOT NULL AND \"ReconciliationState\" IS NOT NULL AND \"ProviderEnvironment\" IN ('test', 'live') AND \"RequestedFeePayer\" IN ('merchant', 'customer'))");
                t.HasCheckConstraint("CK_Payment_ProviderEvidence", "(\"ProviderPaymentId\" IS NULL AND \"ProviderPaymentUrl\" IS NULL AND \"ActualPayableAmount\" IS NULL AND \"ProviderFee\" IS NULL AND \"UniqueAmountAdjustment\" IS NULL AND \"ProviderCreatedAt\" IS NULL AND \"ProviderExpiresAt\" IS NULL) OR (\"ProviderPaymentId\" IS NOT NULL AND \"ProviderPaymentUrl\" IS NOT NULL AND \"ActualPayableAmount\" IS NOT NULL AND \"ProviderFee\" IS NOT NULL AND \"UniqueAmountAdjustment\" IS NOT NULL AND \"ProviderCreatedAt\" IS NOT NULL AND \"ProviderExpiresAt\" IS NOT NULL AND \"ProviderCode\" IS NOT NULL AND \"ActualPayableAmount\" > 0 AND \"ProviderFee\" >= 0 AND \"UniqueAmountAdjustment\" >= 0 AND \"ActualPayableAmount\" = \"Amount\" + \"UniqueAmountAdjustment\" + CASE WHEN \"RequestedFeePayer\" = 'customer' THEN \"ProviderFee\" ELSE 0 END AND (\"ProviderEnvironment\" <> 'test' OR \"ProviderFee\" = 0) AND \"ProviderExpiresAt\" > \"ProviderCreatedAt\")");
            });

            // ================= PaymentMethod Relation =================
            builder.HasOne(p => p.PaymentMethod)
                   .WithMany(m => m.Payments)
                   .HasForeignKey(p => p.PaymentMethodId)
                   .OnDelete(DeleteBehavior.Restrict);

            // ================= Order Relation =================
            builder.HasOne(p => p.Order)
                   .WithMany(o => o.Payments)
                   .HasForeignKey(p => p.OrderId)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
 
 
 

 