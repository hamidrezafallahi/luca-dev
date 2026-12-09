using OnlineShop.Domain.Common;
using OnlineShop.Domain.Enums;

namespace OnlineShop.Domain.Entities;

/// <summary>Owned responsive media and presentation settings for one slot of a Hero preset.</summary>
public sealed class HeroPresetMedia : BaseEntity
{
    public const int MaxGalleryItems = 10;
    public const int MaxPathLength = 500;
    public const int MaxLinkLength = 1000;
    public const int MaxTextLength = 240;

    private HeroPresetMedia() { }

    public int SlideId { get; private set; }
    public HeroDisplayType Preset { get; private set; }
    public HeroMediaRole Role { get; private set; }
    public int DisplayOrder { get; private set; }
    public string? DesktopImageUrl { get; private set; }
    public string? MobileImageUrl { get; private set; }
    public string? DesktopVideoUrl { get; private set; }
    public string? MobileVideoUrl { get; private set; }
    public string? LinkUrl { get; private set; }
    public string? AltFa { get; private set; }
    public string? AltEn { get; private set; }
    public string? CaptionFa { get; private set; }
    public string? CaptionEn { get; private set; }
    public int FocalX { get; private set; }
    public int FocalY { get; private set; }
    public int? ScrollStrength { get; private set; }
    public int? ExtendSections { get; private set; }
    public int CopyX { get; private set; }
    public int CopyY { get; private set; }

    public static bool IsValidSlot(HeroDisplayType preset, HeroMediaRole role, int order) =>
        (preset, role) switch
        {
            (HeroDisplayType.Fullscreen or HeroDisplayType.Video or HeroDisplayType.Split, HeroMediaRole.Main) => order == 0,
            (HeroDisplayType.Parallax or HeroDisplayType.Marquee, HeroMediaRole.Background) => order == 0,
            (HeroDisplayType.Parallax, HeroMediaRole.Layer) => order is >= 0 and <= 2,
            (HeroDisplayType.Marquee, HeroMediaRole.Card) or (HeroDisplayType.Carousel, HeroMediaRole.Slide) =>
                order is >= 0 and < MaxGalleryItems,
            _ => false,
        };

    public static void ValidateLayout(HeroDisplayType preset, IReadOnlyList<(HeroMediaRole Role, int Order)> slots)
    {
        if (preset == HeroDisplayType.Legacy || !Enum.IsDefined(preset) ||
            slots.Any(slot => !IsValidSlot(preset, slot.Role, slot.Order)))
            throw new DomainException("جایگاه یا ترتیب رسانه با مدل هیرو سازگار نیست.");

        foreach (var group in slots.GroupBy(slot => slot.Role))
        {
            if (!group.Select(slot => slot.Order).Order().SequenceEqual(Enumerable.Range(0, group.Count())))
                throw new DomainException("ترتیب رسانه‌ها باید از صفر، پیوسته و بدون تکرار باشد.");
        }

        // An explicitly empty patch restores the corresponding V1 fallback.
        if (slots.Count == 0) return;

        if (preset == HeroDisplayType.Parallax &&
            (slots.Count(slot => slot.Role == HeroMediaRole.Background) != 1 ||
             slots.Count(slot => slot.Role == HeroMediaRole.Layer) is < 2 or > 3))
            throw new DomainException("پارالاکس به یک تصویر پس‌زمینه و دو یا سه لایه نیاز دارد.");

        if (preset == HeroDisplayType.Marquee &&
            (slots.Count(slot => slot.Role == HeroMediaRole.Card) < 2 ||
             slots.Count(slot => slot.Role == HeroMediaRole.Background) > 1))
            throw new DomainException("گالری شناور به حداقل دو کارت نیاز دارد.");
    }

    public static HeroPresetMedia Create(int slideId, HeroDisplayType preset, HeroMediaRole role,
        int order, HeroMediaContent content, int userId)
    {
        if (slideId <= 0 || !IsValidSlot(preset, role, order))
            throw new DomainException("جایگاه یا ترتیب رسانه با مدل هیرو سازگار نیست.");

        var desktopImage = Clean(content.DesktopImageUrl, MaxPathLength);
        var mobileImage = Clean(content.MobileImageUrl, MaxPathLength);
        var desktopVideo = Clean(content.DesktopVideoUrl, MaxPathLength);
        var mobileVideo = Clean(content.MobileVideoUrl, MaxPathLength);

        if (desktopImage is null && mobileImage is null)
            throw new DomainException(preset == HeroDisplayType.Video
                ? "مدل ویدیو به حداقل یک پوستر نیاز دارد."
                : "برای هر مورد هیرو حداقل یک تصویر انتخاب کنید.");
        if (preset == HeroDisplayType.Video && desktopVideo is null && mobileVideo is null)
            throw new DomainException("مدل ویدیو به حداقل یک فایل ویدیو نیاز دارد.");
        if (preset != HeroDisplayType.Video && (desktopVideo is not null || mobileVideo is not null))
            throw new DomainException("ویدیو فقط برای مدل ویدیویی مجاز است.");

        ValidatePresentation(role, content.LinkUrl, content.FocalX, content.FocalY,
            content.ScrollStrength, content.ExtendSections, content.CopyX, content.CopyY);

        var media = new HeroPresetMedia
        {
            SlideId = slideId,
            Preset = preset,
            Role = role,
            DisplayOrder = order,
            DesktopImageUrl = desktopImage,
            MobileImageUrl = mobileImage,
            DesktopVideoUrl = desktopVideo,
            MobileVideoUrl = mobileVideo,
            LinkUrl = Clean(content.LinkUrl, MaxLinkLength),
            AltFa = Clean(content.AltFa, MaxTextLength),
            AltEn = Clean(content.AltEn, MaxTextLength),
            CaptionFa = Clean(content.CaptionFa, MaxTextLength),
            CaptionEn = Clean(content.CaptionEn, MaxTextLength),
            FocalX = content.FocalX,
            FocalY = content.FocalY,
            ScrollStrength = role == HeroMediaRole.Layer ? content.ScrollStrength : null,
            ExtendSections = role == HeroMediaRole.Background ? content.ExtendSections ?? 2 : null,
            CopyX = content.CopyX,
            CopyY = content.CopyY,
        };
        media.MarkCreated(userId);
        return media;
    }

    public static void ValidatePresentation(HeroMediaRole role, string? linkUrl, int focalX, int focalY,
        int? scrollStrength, int? extendSections, int copyX = 50, int copyY = 50)
    {
        if (focalX is < 0 or > 100 || focalY is < 0 or > 100 || copyX is < 0 or > 100 || copyY is < 0 or > 100)
            throw new DomainException("مختصات نقطهٔ کانونی باید بین ۰ تا ۱۰۰ باشد.");
        if (scrollStrength is < -100 or > 100 ||
            (scrollStrength.HasValue && role != HeroMediaRole.Layer))
            throw new DomainException("شدت حرکت فقط برای لایه و بین ۱۰۰- تا ۱۰۰ مجاز است.");
        if (extendSections is < 2 or > 3 ||
            (extendSections.HasValue && role != HeroMediaRole.Background))
            throw new DomainException("پوشش پارالاکس فقط برای پس‌زمینه و برای دو یا سه بخش مجاز است.");

        var link = Clean(linkUrl, MaxLinkLength);
        if (link is not null && !IsSafeDestination(link))
            throw new DomainException("مقصد رسانه باید یک مسیر سایت یا نشانی معتبر HTTP یا HTTPS باشد.");
    }

    private static bool IsSafeDestination(string link)
    {
        if (link.StartsWith("//", StringComparison.Ordinal) || link.Contains('\\') || link.Any(char.IsControl))
            return false;

        if (link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            link.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Host.Length > 0 && uri.UserInfo.Length == 0;

        return !link.Contains(':') && Uri.TryCreate(link, UriKind.Relative, out _);
    }

    private static string? Clean(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (trimmed?.Length > maxLength)
            throw new DomainException($"متن یا نشانی رسانه حداکثر {maxLength} کاراکتر است.");
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

public sealed record HeroMediaContent(
    string? DesktopImageUrl,
    string? MobileImageUrl,
    string? DesktopVideoUrl,
    string? MobileVideoUrl,
    string? LinkUrl,
    string? AltFa,
    string? AltEn,
    string? CaptionFa,
    string? CaptionEn,
    int FocalX = 50,
    int FocalY = 50,
    int? ScrollStrength = null,
    int? ExtendSections = null,
    int CopyX = 50,
    int CopyY = 50);