namespace OnlineShop.Domain.Enums;

/// <summary>
/// Preset shown for a home-page hero <see cref="Entities.Slide"/>.
/// Stored as a stable integer; API maps to lowercase names.
/// </summary>
public enum HeroDisplayType
{
    Legacy = 0,
    Fullscreen = 1,
    Video = 2,
    Parallax = 3,
    Marquee = 4,
    Carousel = 5,
    Split = 6,
}
