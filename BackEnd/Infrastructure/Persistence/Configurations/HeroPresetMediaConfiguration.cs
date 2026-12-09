using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;

namespace OnlineShop.Infrastructure.Persistence.Configurations;

public sealed class HeroPresetMediaConfiguration : IEntityTypeConfiguration<HeroPresetMedia>
{
    public void Configure(EntityTypeBuilder<HeroPresetMedia> builder)
    {
        builder.HasKey(media => media.Id);
        builder.Property(media => media.Id).ValueGeneratedOnAdd();
        builder.Property(media => media.Preset).HasConversion<int>();
        builder.Property(media => media.Role).HasConversion<int>();
        builder.Property(media => media.DesktopImageUrl).HasMaxLength(HeroPresetMedia.MaxPathLength);
        builder.Property(media => media.MobileImageUrl).HasMaxLength(HeroPresetMedia.MaxPathLength);
        builder.Property(media => media.DesktopVideoUrl).HasMaxLength(HeroPresetMedia.MaxPathLength);
        builder.Property(media => media.MobileVideoUrl).HasMaxLength(HeroPresetMedia.MaxPathLength);
        builder.Property(media => media.LinkUrl).HasMaxLength(HeroPresetMedia.MaxLinkLength);
        builder.Property(media => media.AltFa).HasMaxLength(HeroPresetMedia.MaxTextLength);
        builder.Property(media => media.AltEn).HasMaxLength(HeroPresetMedia.MaxTextLength);
        builder.Property(media => media.CaptionFa).HasMaxLength(HeroPresetMedia.MaxTextLength);
        builder.Property(media => media.CaptionEn).HasMaxLength(HeroPresetMedia.MaxTextLength);
        builder.Property(media => media.CopyX).HasDefaultValue(50);
        builder.Property(media => media.CopyY).HasDefaultValue(50);

        builder.HasIndex(media => new { media.SlideId, media.Preset, media.Role, media.DisplayOrder })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasOne<Slide>()
            .WithMany()
            .HasForeignKey(media => media.SlideId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("HeroPresetMedia", table =>
        {
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_PresetRoleOrder",
                $"""
                ("Preset" IN ({(int)HeroDisplayType.Fullscreen}, {(int)HeroDisplayType.Video}, {(int)HeroDisplayType.Split}) AND "Role" = {(int)HeroMediaRole.Main} AND "DisplayOrder" = 0)
                OR ("Preset" IN ({(int)HeroDisplayType.Parallax}, {(int)HeroDisplayType.Marquee}) AND "Role" = {(int)HeroMediaRole.Background} AND "DisplayOrder" = 0)
                OR ("Preset" = {(int)HeroDisplayType.Parallax} AND "Role" = {(int)HeroMediaRole.Layer} AND "DisplayOrder" BETWEEN 0 AND 2)
                OR ("Preset" = {(int)HeroDisplayType.Marquee} AND "Role" = {(int)HeroMediaRole.Card} AND "DisplayOrder" BETWEEN 0 AND {HeroPresetMedia.MaxGalleryItems - 1})
                OR ("Preset" = {(int)HeroDisplayType.Carousel} AND "Role" = {(int)HeroMediaRole.Slide} AND "DisplayOrder" BETWEEN 0 AND {HeroPresetMedia.MaxGalleryItems - 1})
                """);
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_ImageRequired",
                "\"DesktopImageUrl\" IS NOT NULL OR \"MobileImageUrl\" IS NOT NULL");
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_VideoByPreset",
                $"""
                ("Preset" = {(int)HeroDisplayType.Video} AND ("DesktopVideoUrl" IS NOT NULL OR "MobileVideoUrl" IS NOT NULL))
                OR ("Preset" <> {(int)HeroDisplayType.Video} AND "DesktopVideoUrl" IS NULL AND "MobileVideoUrl" IS NULL)
                """);
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_FocalPoint",
                "\"FocalX\" BETWEEN 0 AND 100 AND \"FocalY\" BETWEEN 0 AND 100");
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_CopyAnchor",
                "\"CopyX\" BETWEEN 0 AND 100 AND \"CopyY\" BETWEEN 0 AND 100");
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_ScrollStrength",
                $"\"ScrollStrength\" IS NULL OR (\"Role\" = {(int)HeroMediaRole.Layer} AND \"ScrollStrength\" BETWEEN -100 AND 100)");
            table.HasCheckConstraint(
                "CK_HeroPresetMedia_ExtendSections",
                $"\"ExtendSections\" IS NULL OR (\"Role\" = {(int)HeroMediaRole.Background} AND \"ExtendSections\" BETWEEN 2 AND 3)");
        });
    }
}
