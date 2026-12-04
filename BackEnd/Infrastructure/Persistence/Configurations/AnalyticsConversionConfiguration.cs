using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class AnalyticsConversionConfiguration : IEntityTypeConfiguration<AnalyticsConversion>
{
    public void Configure(EntityTypeBuilder<AnalyticsConversion> builder)
    {
        builder.ToTable("AnalyticsConversions");
        builder.HasKey(conversion => new { conversion.Kind, conversion.BusinessId });
        builder.Property(conversion => conversion.Kind).HasMaxLength(32);
        builder.Property(conversion => conversion.Path).HasMaxLength(512);
        builder.Property(conversion => conversion.Locale).HasMaxLength(8);
        builder.Property(conversion => conversion.Source).HasMaxLength(255);
        builder.Property(conversion => conversion.Medium).HasMaxLength(128);
        builder.Property(conversion => conversion.Campaign).HasMaxLength(128);
        builder.Property(conversion => conversion.Channel).HasMaxLength(32);
        builder.Property(conversion => conversion.CreatedAtUtc).HasColumnType("timestamp with time zone");
        builder.Property(conversion => conversion.ConfirmedAtUtc).HasColumnType("timestamp with time zone");
        builder.HasIndex(conversion => conversion.ConfirmedAtUtc);
        builder.HasIndex(conversion => conversion.CreatedAtUtc);
        builder.HasIndex(conversion => conversion.SessionId);
    }
}
