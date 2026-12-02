using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class HeroSlideItemConfiguration : IEntityTypeConfiguration<HeroSlideItem>
{
    public void Configure(EntityTypeBuilder<HeroSlideItem> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.HeroSlideId).IsRequired();
        builder.Property(x => x.ItemSlideId).IsRequired();
        builder.Property(x => x.DisplayOrder).IsRequired();

        builder.HasIndex(x => new { x.HeroSlideId, x.ItemSlideId })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");
        builder.HasIndex(x => new { x.HeroSlideId, x.DisplayOrder })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.ToTable("HeroSlideItems", t =>
        {
            t.HasCheckConstraint("CK_HeroSlideItems_NoSelf", "\"HeroSlideId\" <> \"ItemSlideId\"");
            t.HasCheckConstraint(
                "CK_HeroSlideItems_DisplayOrder",
                $"\"DisplayOrder\" >= {HeroSlideItem.MinDisplayOrder} AND \"DisplayOrder\" <= {HeroSlideItem.MaxDisplayOrder}");
        });

        builder.HasOne<Slide>()
            .WithMany()
            .HasForeignKey(x => x.HeroSlideId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Slide>()
            .WithMany()
            .HasForeignKey(x => x.ItemSlideId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
