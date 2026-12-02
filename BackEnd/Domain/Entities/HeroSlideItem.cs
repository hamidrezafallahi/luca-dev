using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Entities;

/// <summary>
/// Ordered companion banner for marquee/carousel presets. Points at an existing
/// <see cref="Slide"/>; does not copy media paths. The primary slide is implicit index 0.
/// </summary>
public class HeroSlideItem : BaseEntity
{
    public const int MinDisplayOrder = 1;
    public const int MaxDisplayOrder = 7;

    private HeroSlideItem() { }

    public int HeroSlideId { get; private set; }
    public int ItemSlideId { get; private set; }
    public int DisplayOrder { get; private set; }

    public static HeroSlideItem Create(int heroSlideId, int itemSlideId, int displayOrder, int currentUserId)
    {
        if (heroSlideId <= 0 || itemSlideId <= 0)
            throw new DomainException("بنر همراه نامعتبر است");
        if (heroSlideId == itemSlideId)
            throw new DomainException("بنر اصلی نمی‌تواند بنر همراه خودش باشد");
        if (displayOrder < MinDisplayOrder || displayOrder > MaxDisplayOrder)
            throw new DomainException($"ترتیب بنر همراه باید بین {MinDisplayOrder} و {MaxDisplayOrder} باشد");

        var item = new HeroSlideItem
        {
            HeroSlideId = heroSlideId,
            ItemSlideId = itemSlideId,
            DisplayOrder = displayOrder,
        };
        item.MarkCreated(currentUserId);
        return item;
    }
}
