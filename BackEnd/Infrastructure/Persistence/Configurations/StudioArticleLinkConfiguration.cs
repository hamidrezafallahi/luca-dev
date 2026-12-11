using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class StudioArticleLinkConfiguration : IEntityTypeConfiguration<StudioArticleLink>
{
    public void Configure(EntityTypeBuilder<StudioArticleLink> b)
    {
        b.ToTable("StudioArticleLinks");
        b.HasKey(x => x.Id);
        b.Property(x => x.ClientId).HasMaxLength(64).IsRequired();
        b.Property(x => x.ExternalId).HasMaxLength(128).IsRequired();
        b.Property(x => x.IntentId).HasMaxLength(128).IsRequired();
        b.Property(x => x.ContentHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.SnapshotHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.DraftKey).HasMaxLength(128).IsRequired();
        b.Property(x => x.PublishKey).HasMaxLength(128);
        b.HasIndex(x => new { x.ClientId, x.ExternalId, x.Revision }).IsUnique();
        b.HasIndex(x => new { x.ClientId, x.DraftKey }).IsUnique();
        b.HasIndex(x => new { x.ClientId, x.PublishKey }).IsUnique();
        b.HasIndex(x => x.BlogId).IsUnique();
        b.HasOne(x => x.Blog).WithOne().HasForeignKey<StudioArticleLink>(x => x.BlogId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
