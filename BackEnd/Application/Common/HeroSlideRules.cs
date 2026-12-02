using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;

namespace Application.Common;

public static class HeroSlideRules
{
    public static bool NeedsCompanions(HeroDisplayType type) =>
        type is HeroDisplayType.Marquee or HeroDisplayType.Carousel;

    public static string? Validate(
        Slide slide,
        HeroDisplayType type,
        IReadOnlyList<Slide> companions)
    {
        if (!Enum.IsDefined(type))
            return "نوع نمایش هیرو نامعتبر است";

        switch (type)
        {
            case HeroDisplayType.Video:
                if (string.IsNullOrWhiteSpace(slide.BannerUrl))
                    return "مدل ویدیو به پوستر نیاز دارد";
                if (string.IsNullOrWhiteSpace(slide.VideoUrl) && string.IsNullOrWhiteSpace(slide.MobileVideoUrl))
                    return "مدل ویدیو به حداقل یک فایل ویدیو نیاز دارد";
                return null;
            case HeroDisplayType.Split:
                var hasCopy = !string.IsNullOrWhiteSpace(slide.BannerTitle)
                    || !string.IsNullOrWhiteSpace(slide.BannerDescription)
                    || !string.IsNullOrWhiteSpace(slide.SecondUrl);
                if (!hasCopy)
                    return "مدل دو بخشی به عنوان، توضیح یا لینک دوم نیاز دارد";
                return null;
            case HeroDisplayType.Marquee:
            case HeroDisplayType.Carousel:
                return ValidateCompanions(slide.Id, companions);
            default:
                return null;
        }
    }

    public static string? ValidateCompanions(int primaryId, IReadOnlyList<Slide> companions)
    {
        if (companions.Count is < 1 or > HeroSlideItem.MaxDisplayOrder)
            return "مدل چندبنری به ۱ تا ۷ بنر همراه فعال با تصویر نیاز دارد";

        var seen = new HashSet<int>();
        foreach (var item in companions)
        {
            if (item.Id == primaryId)
                return "بنر اصلی نمی‌تواند بنر همراه خودش باشد";
            if (!seen.Add(item.Id))
                return "بنر همراه تکراری است";
            if (!item.IsActive || item.IsDeleted)
                return "بنر همراه باید فعال و حذف‌نشده باشد";
            if (string.IsNullOrWhiteSpace(item.BannerUrl))
                return "هر بنر همراه باید تصویر داشته باشد";
        }

        return null;
    }
}
