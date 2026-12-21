using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace OnlineShop.Infrastructure.Configurations;

public sealed class IndexNowSubmissionConfiguration : IEntityTypeConfiguration<IndexNowSubmission>
{
    public void Configure(EntityTypeBuilder<IndexNowSubmission> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Url).IsRequired();
        builder.Property(x => x.Status).IsRequired().HasMaxLength(32);
        builder.Property(x => x.ErrorMessage).HasMaxLength(300);
        builder.Property(x => x.JobId).HasMaxLength(128);
        builder.HasIndex(x => new { x.CreatedAtUtc, x.Id });
        builder.HasIndex(x => x.BatchId);
    }
}
