using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class AnalyticsSettingsConfiguration : IEntityTypeConfiguration<AnalyticsSettings>
{
    public void Configure(EntityTypeBuilder<AnalyticsSettings> builder)
    {
        builder.ToTable("AnalyticsSettings", table => table.HasCheckConstraint("CK_AnalyticsSettings_Singleton", "\"Id\" = 1"));
        builder.HasKey(settings => settings.Id);
        builder.Property(settings => settings.Id).ValueGeneratedNever();
        builder.Property(settings => settings.ReportingTimeZone).HasMaxLength(64);
        builder.Property(settings => settings.ExcludedPaths).HasColumnType("text[]");
        builder.Property(settings => settings.AllowedUtmParameters).HasColumnType("text[]");
        builder.Property(settings => settings.ExcludedReferrers).HasColumnType("text[]");
        builder.Property(settings => settings.ExcludedNetworks).HasColumnType("text[]");
        builder.HasData(new AnalyticsSettings());
    }
}

public sealed class AnalyticsSessionConfiguration : IEntityTypeConfiguration<AnalyticsSession>
{
    public void Configure(EntityTypeBuilder<AnalyticsSession> builder)
    {
        builder.ToTable("AnalyticsSessions");
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();
        builder.Property(session => session.StartedAtUtc).HasColumnType("timestamp with time zone")
            .HasConversion(value => value, value => value.ToUniversalTime());
        builder.Property(session => session.LastActivityAtUtc).HasColumnType("timestamp with time zone")
            .HasConversion(value => value, value => value.ToUniversalTime());
        builder.Property(session => session.FirstSource).HasMaxLength(253);
        builder.Property(session => session.FirstMedium).HasMaxLength(80);
        builder.Property(session => session.FirstCampaign).HasMaxLength(120);
        builder.Property(session => session.FirstChannel).HasMaxLength(16);
        builder.Property(session => session.LastSource).HasMaxLength(253);
        builder.Property(session => session.LastMedium).HasMaxLength(80);
        builder.Property(session => session.LastCampaign).HasMaxLength(120);
        builder.Property(session => session.LastChannel).HasMaxLength(16);
        builder.HasIndex(session => new { session.VisitorId, session.LastActivityAtUtc });
        builder.HasIndex(session => session.LastActivityAtUtc);
        builder.HasIndex(session => session.StartedAtUtc);
    }
}

public sealed class AnalyticsVisitConfiguration : IEntityTypeConfiguration<AnalyticsVisit>
{
    public void Configure(EntityTypeBuilder<AnalyticsVisit> builder)
    {
        builder.ToTable("AnalyticsVisits");
        builder.HasKey(visit => visit.Id);
        builder.Property(visit => visit.Id).ValueGeneratedNever();
        builder.Property(visit => visit.Path).HasMaxLength(512);
        builder.Property(visit => visit.Locale).HasMaxLength(2);
        builder.Property(visit => visit.Title).HasMaxLength(200);
        builder.Property(visit => visit.ReferrerHost).HasMaxLength(253);
        builder.Property(visit => visit.Source).HasMaxLength(253);
        builder.Property(visit => visit.Medium).HasMaxLength(80);
        builder.Property(visit => visit.Campaign).HasMaxLength(120);
        builder.Property(visit => visit.Term).HasMaxLength(120);
        builder.Property(visit => visit.Content).HasMaxLength(120);
        builder.Property(visit => visit.Channel).HasMaxLength(16);
        builder.Property(visit => visit.EnteredAtUtc).HasColumnType("timestamp with time zone")
            .HasConversion(value => value, value => value.ToUniversalTime());
        builder.Property(visit => visit.LastSeenAtUtc).HasColumnType("timestamp with time zone")
            .HasConversion(value => value, value => value.ToUniversalTime());
        builder.Property(visit => visit.ExitedAtUtc).HasColumnType("timestamp with time zone")
            .HasConversion(value => value, value => value.HasValue ? value.Value.ToUniversalTime() : (DateTime?)null);
        builder.HasIndex(visit => visit.EnteredAtUtc);
        builder.HasIndex(visit => new { visit.Path, visit.EnteredAtUtc });
        builder.HasIndex(visit => new { visit.SessionId, visit.SessionPosition }).IsUnique();
        builder.HasOne(visit => visit.Session).WithMany(session => session.Visits)
            .HasForeignKey(visit => visit.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}
