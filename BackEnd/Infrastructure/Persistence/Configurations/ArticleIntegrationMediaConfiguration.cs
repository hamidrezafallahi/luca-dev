using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class ArticleIntegrationMediaConfiguration : IEntityTypeConfiguration<ArticleIntegrationMedia>
{
    public void Configure(EntityTypeBuilder<ArticleIntegrationMedia> b)
    {
        b.ToTable("ArticleIntegrationMedia");
        b.HasKey(x => x.BlogId);
        b.Property(x => x.BlogId).ValueGeneratedNever();
        b.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        b.Property(x => x.Bytes).IsRequired();
        b.HasOne(x => x.Blog).WithOne().HasForeignKey<ArticleIntegrationMedia>(x => x.BlogId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
