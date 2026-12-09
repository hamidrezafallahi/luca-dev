using OnlineShop.Domain.Common;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using Xunit;

namespace Application.Tests;

public sealed class HeroPresetMediaTests
{
    [Fact]
    public void Carousel_accepts_ten_slots_with_independent_destinations()
    {
        var items = Enumerable.Range(0, 10)
            .Select(index => HeroPresetMedia.Create(
                1, HeroDisplayType.Carousel, HeroMediaRole.Slide, index,
                Image with { LinkUrl = $"/products/campaign-{index}" }, 2))
            .ToArray();

        HeroPresetMedia.ValidateLayout(HeroDisplayType.Carousel,
            items.Select(item => (item.Role, item.DisplayOrder)).ToArray());

        Assert.Equal(Enumerable.Range(0, 10), items.Select(item => item.DisplayOrder));
        Assert.Equal(10, items.Select(item => item.LinkUrl).Distinct().Count());
        Assert.All(items, item => Assert.Equal(1, item.SlideId));
        Assert.Throws<DomainException>(() =>
            HeroPresetMedia.Create(1, HeroDisplayType.Carousel, HeroMediaRole.Slide, 10, Image, 2));
    }

    [Fact]
    public void Gallery_allows_an_optional_background_with_two_cards()
    {
        HeroPresetMedia.ValidateLayout(HeroDisplayType.Marquee,
            [(HeroMediaRole.Background, 0), (HeroMediaRole.Card, 0), (HeroMediaRole.Card, 1)]);
        Assert.NotNull(HeroPresetMedia.Create(1, HeroDisplayType.Marquee, HeroMediaRole.Background, 0, Image, 2));
        Assert.Throws<DomainException>(() => HeroPresetMedia.ValidateLayout(HeroDisplayType.Marquee,
            [(HeroMediaRole.Background, 0), (HeroMediaRole.Card, 0)]));
    }

    [Fact]
    public void Gallery_layout_rejects_duplicate_and_nonconsecutive_positions()
    {
        Assert.Throws<DomainException>(() => HeroPresetMedia.ValidateLayout(HeroDisplayType.Marquee,
            [(HeroMediaRole.Card, 0), (HeroMediaRole.Card, 0)]));
        Assert.Throws<DomainException>(() => HeroPresetMedia.ValidateLayout(HeroDisplayType.Carousel,
            [(HeroMediaRole.Slide, 0), (HeroMediaRole.Slide, 2)]));
    }

    [Fact]
    public void Parallax_requires_a_background_and_two_or_three_layers()
    {
        var valid = new[] { (HeroMediaRole.Background, 0), (HeroMediaRole.Layer, 0), (HeroMediaRole.Layer, 1) };
        HeroPresetMedia.ValidateLayout(HeroDisplayType.Parallax, valid);
        HeroPresetMedia.ValidateLayout(HeroDisplayType.Parallax, [.. valid, (HeroMediaRole.Layer, 2)]);

        Assert.Throws<DomainException>(() => HeroPresetMedia.ValidateLayout(HeroDisplayType.Parallax,
            [(HeroMediaRole.Background, 0), (HeroMediaRole.Layer, 0)]));
        Assert.Throws<DomainException>(() => HeroPresetMedia.ValidateLayout(HeroDisplayType.Parallax,
            [(HeroMediaRole.Layer, 0), (HeroMediaRole.Layer, 1), (HeroMediaRole.Layer, 2)]));
        Assert.Throws<DomainException>(() => HeroPresetMedia.ValidateLayout(HeroDisplayType.Parallax,
            [.. valid, (HeroMediaRole.Layer, 2), (HeroMediaRole.Layer, 3)]));
    }

    [Fact]
    public void Parallax_bounds_apply_to_the_corresponding_media_role()
    {
        var background = HeroPresetMedia.Create(1, HeroDisplayType.Parallax, HeroMediaRole.Background,
            0, Image with { ExtendSections = 3 }, 2);
        var layer = HeroPresetMedia.Create(1, HeroDisplayType.Parallax, HeroMediaRole.Layer,
            0, Image with { ScrollStrength = -100, CopyX = 12, CopyY = 80 }, 2);

        Assert.Equal(3, background.ExtendSections);
        Assert.Equal(-100, layer.ScrollStrength);
        Assert.Equal(12, layer.CopyX);
        Assert.Equal(80, layer.CopyY);
        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Parallax,
            HeroMediaRole.Layer, 0, Image with { ScrollStrength = 101 }, 2));
        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Parallax,
            HeroMediaRole.Layer, 0, Image with { ExtendSections = 2 }, 2));
        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Parallax,
            HeroMediaRole.Background, 0, Image with { ExtendSections = 4 }, 2));
    }

    [Fact]
    public void Video_allows_shared_variants_and_requires_a_poster_and_video()
    {
        var shared = Image with { DesktopVideoUrl = "uploads/landingslides/1/loop.mp4" };
        var media = HeroPresetMedia.Create(1, HeroDisplayType.Video, HeroMediaRole.Main, 0, shared, 2);
        Assert.Equal(shared.DesktopImageUrl, media.DesktopImageUrl);
        Assert.Equal(shared.DesktopVideoUrl, media.DesktopVideoUrl);
        Assert.Null(media.MobileImageUrl);
        Assert.Null(media.MobileVideoUrl);

        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Video,
            HeroMediaRole.Main, 0, Image, 2));
        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Video,
            HeroMediaRole.Main, 0, shared with { DesktopImageUrl = null }, 2));
        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Fullscreen,
            HeroMediaRole.Main, 0, shared, 2));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("//other.example/products")]
    [InlineData("https://name@other.example/products")]
    [InlineData("/products\\outside")]
    public void Destination_rejects_an_unsafe_or_ambiguous_link(string value)
    {
        Assert.Throws<DomainException>(() => HeroPresetMedia.Create(1, HeroDisplayType.Carousel,
            HeroMediaRole.Slide, 0, Image with { LinkUrl = value }, 2));
    }

    private static readonly HeroMediaContent Image = new(
        "uploads/landingslides/1/banner.webp", null, null, null, null, "تصویر", "Image", null, null);
}