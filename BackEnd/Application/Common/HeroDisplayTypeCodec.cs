using OnlineShop.Domain.Enums;

namespace Application.Common;

public static class HeroDisplayTypeCodec
{
    public static string ToApi(HeroDisplayType value) => value switch
    {
        HeroDisplayType.Fullscreen => "fullscreen",
        HeroDisplayType.Video => "video",
        HeroDisplayType.Parallax => "parallax",
        HeroDisplayType.Marquee => "marquee",
        HeroDisplayType.Carousel => "carousel",
        HeroDisplayType.Split => "split",
        _ => "legacy",
    };

    /// <summary>
    /// Empty or omitted form values preserve the current type. Unknown tokens fail.
    /// Integers are rejected so the public contract stays lowercase names.
    /// </summary>
    public static bool TryParse(string? raw, out HeroDisplayType value, out bool provided)
    {
        value = HeroDisplayType.Legacy;
        if (raw is null)
        {
            provided = false;
            return true;
        }

        var token = raw.Trim();
        if (token.Length == 0)
        {
            provided = false;
            return true;
        }

        provided = true;
        value = token.ToLowerInvariant() switch
        {
            "legacy" => HeroDisplayType.Legacy,
            "fullscreen" => HeroDisplayType.Fullscreen,
            "video" => HeroDisplayType.Video,
            "parallax" => HeroDisplayType.Parallax,
            "marquee" => HeroDisplayType.Marquee,
            "carousel" => HeroDisplayType.Carousel,
            "split" => HeroDisplayType.Split,
            _ => (HeroDisplayType)(-1),
        };
        return Enum.IsDefined(value);
    }

    /// <summary>
    /// Omitted/null = preserve. Empty string = explicit clear. Comma-separated ids otherwise.
    /// </summary>
    public static bool TryParseItemIds(string? raw, out int[]? ids, out bool provided)
    {
        ids = null;
        if (raw is null)
        {
            provided = false;
            return true;
        }

        provided = true;
        var token = raw.Trim();
        if (token.Length == 0)
        {
            ids = [];
            return true;
        }

        var parts = token.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var list = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var id) || id <= 0)
            {
                ids = null;
                return false;
            }
            list[i] = id;
        }

        ids = list;
        return true;
    }
}
