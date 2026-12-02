using Application.Common;
using OnlineShop.Domain.Common;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using Xunit;

namespace Application.Tests;

public class HeroDisplayTypeTests
{
    [Fact]
    public void New_slide_defaults_to_legacy()
    {
        var slide = Slide.Create(1, "products", null, "Title", "Text");
        Assert.Equal(HeroDisplayType.Legacy, slide.HeroDisplayType);
    }

    [Fact]
    public void SetHeroDisplayType_rejects_undefined_values()
    {
        var slide = Slide.Create(1, "products", null, null, null);
        Assert.Throws<DomainException>(() => slide.SetHeroDisplayType((HeroDisplayType)99, 1));
    }

    [Fact]
    public void Codec_maps_names_and_rejects_integers()
    {
        Assert.True(HeroDisplayTypeCodec.TryParse("carousel", out var type, out var provided));
        Assert.True(provided);
        Assert.Equal(HeroDisplayType.Carousel, type);
        Assert.Equal("carousel", HeroDisplayTypeCodec.ToApi(type));

        Assert.True(HeroDisplayTypeCodec.TryParse("", out _, out var omitted));
        Assert.False(omitted);

        Assert.False(HeroDisplayTypeCodec.TryParse("5", out _, out _));
        Assert.False(HeroDisplayTypeCodec.TryParse("unknown", out _, out _));
    }

    [Fact]
    public void Companion_ids_empty_clears_and_omission_preserves()
    {
        Assert.True(HeroDisplayTypeCodec.TryParseItemIds(null, out var omitted, out var provided));
        Assert.False(provided);
        Assert.Null(omitted);

        Assert.True(HeroDisplayTypeCodec.TryParseItemIds("", out var cleared, out var clearProvided));
        Assert.True(clearProvided);
        Assert.Empty(cleared!);

        Assert.True(HeroDisplayTypeCodec.TryParseItemIds("57, 63", out var ids, out _));
        Assert.Equal(new[] { 57, 63 }, ids);
        Assert.False(HeroDisplayTypeCodec.TryParseItemIds("a,1", out _, out _));
    }

    [Fact]
    public void Video_and_split_and_multi_rules()
    {
        var slide = Slide.Create(1, "products", null, null, null);
        slide.Update(1, "uploads/a.webp", null, null, null, null);

        Assert.Equal("مدل ویدیو به حداقل یک فایل ویدیو نیاز دارد",
            HeroSlideRules.Validate(slide, HeroDisplayType.Video, []));

        Assert.Equal("مدل دو بخشی به عنوان، توضیح یا لینک دوم نیاز دارد",
            HeroSlideRules.Validate(slide, HeroDisplayType.Split, []));

        slide.Update(1, null, null, null, "Title", null);
        Assert.Null(HeroSlideRules.Validate(slide, HeroDisplayType.Split, []));

        var other = Slide.Create(1, "products", null, null, null);
        typeof(OnlineShop.Domain.Entities.BaseEntity).GetProperty("Id")!.SetValue(other, 2);
        other.Update(1, "uploads/b.webp", null, null, null, null);

        Assert.Equal("مدل چندبنری به ۱ تا ۷ بنر همراه فعال با تصویر نیاز دارد",
            HeroSlideRules.Validate(slide, HeroDisplayType.Marquee, []));
        Assert.Null(HeroSlideRules.Validate(slide, HeroDisplayType.Marquee, [other]));
    }

    [Fact]
    public void Companion_entity_rejects_self_and_bad_order()
    {
        Assert.Throws<DomainException>(() => HeroSlideItem.Create(1, 1, 1, 1));
        Assert.Throws<DomainException>(() => HeroSlideItem.Create(1, 2, 0, 1));
        var item = HeroSlideItem.Create(4, 8, 3, 1);
        Assert.Equal(4, item.HeroSlideId);
        Assert.Equal(8, item.ItemSlideId);
        Assert.Equal(3, item.DisplayOrder);
    }
}
