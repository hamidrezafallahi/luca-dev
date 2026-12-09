using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using OnlineShop.Domain.Common;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;

namespace Application.Common;

internal sealed record HeroMediaPatch(
    IReadOnlyDictionary<HeroDisplayType, HeroMediaPatchItem[]> Presets,
    IReadOnlyList<IFormFile> Files)
{
    public const int MaxImageBytes = 8 * 1024 * 1024;
    public const int MaxVideoBytes = 30 * 1024 * 1024;
    private const int MaxFiles = (1 + 4 + 11 + 10 + 1) * 2 + 4;
    private const int MaxDraftCharacters = 100_000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
        NumberHandling = JsonNumberHandling.Strict,
    };

    public static HeroMediaPatch Parse(string? json, IReadOnlyList<IFormFile>? files)
    {
        files ??= [];
        if (json?.Length > MaxDraftCharacters || files.Count > MaxFiles)
            throw new DomainException("تعداد یا حجم اطلاعات رسانهٔ هیرو بیش از حد مجاز است.");

        HeroMediaPresetDraft[]? drafts = [];
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                drafts = JsonSerializer.Deserialize<HeroMediaPresetDraft[]>(json, JsonOptions);
            }
            catch (JsonException)
            {
                throw new DomainException("قالب تنظیمات رسانهٔ هیرو معتبر نیست.");
            }
        }

        if (drafts is null || drafts.Length > 6)
            throw new DomainException("فهرست مدل‌های رسانهٔ هیرو معتبر نیست.");

        var presets = new Dictionary<HeroDisplayType, HeroMediaPatchItem[]>();
        var usedFiles = new HashSet<int>();
        var usedIds = new HashSet<int>();
        foreach (var draft in drafts)
        {
            if (draft is null || !HeroDisplayTypeCodec.TryParse(draft.Preset, out var preset, out var provided) ||
                !provided || preset == HeroDisplayType.Legacy || draft.Items is null ||
                draft.Items.Length > HeroPresetMedia.MaxGalleryItems + 1 || presets.ContainsKey(preset))
                throw new DomainException("فهرست مدل‌های رسانهٔ هیرو معتبر نیست.");

            var items = new List<HeroMediaPatchItem>(draft.Items.Length);
            foreach (var item in draft.Items)
            {
                if (item is null || !TryReadRole(item.Role, out var role))
                    throw new DomainException("نقش رسانهٔ هیرو معتبر نیست.");
                if (item.Id is int id && (id <= 0 || !usedIds.Add(id)))
                    throw new DomainException("شناسهٔ رسانهٔ هیرو معتبر نیست یا تکرار شده است.");

                HeroPresetMedia.ValidatePresentation(role, item.LinkUrl, item.FocalX, item.FocalY,
                    item.ScrollStrength, item.ExtendSections, item.CopyX, item.CopyY);
                if (new[] { item.AltFa, item.AltEn, item.CaptionFa, item.CaptionEn }
                    .Any(text => text?.Trim().Length > HeroPresetMedia.MaxTextLength))
                    throw new DomainException($"متن رسانه حداکثر {HeroPresetMedia.MaxTextLength} کاراکتر است.");

                ValidateFile(item.DesktopImageFile, item.RemoveDesktopImage, MaxImageBytes);
                ValidateFile(item.MobileImageFile, item.RemoveMobileImage, MaxImageBytes);
                if (preset == HeroDisplayType.Video)
                {
                    ValidateFile(item.DesktopVideoFile, item.RemoveDesktopVideo, MaxVideoBytes);
                    ValidateFile(item.MobileVideoFile, item.RemoveMobileVideo, MaxVideoBytes);
                }
                else if (item.DesktopVideoFile.HasValue || item.MobileVideoFile.HasValue ||
                    item.RemoveDesktopVideo || item.RemoveMobileVideo)
                {
                    throw new DomainException("ویدیو فقط برای مدل ویدیویی مجاز است.");
                }

                items.Add(new HeroMediaPatchItem(role, item));
            }

            HeroPresetMedia.ValidateLayout(preset, items.Select(item => (item.Role, item.Draft.DisplayOrder)).ToArray());
            presets.Add(preset, items.ToArray());
        }

        if (usedFiles.Count != files.Count)
            throw new DomainException("فایلی بدون جایگاه معتبر در تنظیمات هیرو فرستاده شده است.");

        return new HeroMediaPatch(presets, files);

        void ValidateFile(int? index, bool remove, int maxBytes)
        {
            if (index is not int position) return;
            if (remove || position < 0 || position >= files.Count || !usedFiles.Add(position))
                throw new DomainException("ارجاع به فایل رسانهٔ هیرو معتبر نیست یا تکرار شده است.");
            if (files[position].Length <= 0 || files[position].Length > maxBytes)
                throw new DomainException($"حجم هر فایل باید بین ۱ بایت و {maxBytes / 1024 / 1024} مگابایت باشد.");
        }
    }

    private static bool TryReadRole(string? raw, out HeroMediaRole role)
    {
        role = raw?.Trim().ToLowerInvariant() switch
        {
            "main" => HeroMediaRole.Main,
            "background" => HeroMediaRole.Background,
            "layer" => HeroMediaRole.Layer,
            "card" => HeroMediaRole.Card,
            "slide" => HeroMediaRole.Slide,
            _ => (HeroMediaRole)(-1),
        };
        return Enum.IsDefined(role);
    }
}

internal sealed record HeroMediaPatchItem(HeroMediaRole Role, HeroMediaItemDraft Draft);

/// <summary>One preset configuration embedded as typed JSON in the Landing multipart request.</summary>
internal sealed record HeroMediaPresetDraft(string? Preset, HeroMediaItemDraft[]? Items);

/// <summary>Editable attributes and zero-based multipart file indexes for one slot.</summary>
internal sealed record HeroMediaItemDraft
{
    public int? Id { get; init; }
    public string? Role { get; init; }
    public required int DisplayOrder { get; init; }
    public string? LinkUrl { get; init; }
    public string? AltFa { get; init; }
    public string? AltEn { get; init; }
    public string? CaptionFa { get; init; }
    public string? CaptionEn { get; init; }
    public int FocalX { get; init; } = 50;
    public int FocalY { get; init; } = 50;
    public int? ScrollStrength { get; init; }
    public int? ExtendSections { get; init; }
    public int CopyX { get; init; } = 50;
    public int CopyY { get; init; } = 50;
    public int? DesktopImageFile { get; init; }
    public int? MobileImageFile { get; init; }
    public int? DesktopVideoFile { get; init; }
    public int? MobileVideoFile { get; init; }
    public bool RemoveDesktopImage { get; init; }
    public bool RemoveMobileImage { get; init; }
    public bool RemoveDesktopVideo { get; init; }
    public bool RemoveMobileVideo { get; init; }
}