using Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Common;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;

namespace Application.Common;

/// <summary>Validates an independent preset change and stages its normalized rows.</summary>
internal sealed class HeroMediaChanges(
    IReadOnlyList<HeroPresetMedia> current,
    IReadOnlySet<HeroDisplayType> changedPresets,
    IReadOnlyList<HeroPresetMedia> replacements)
{
    private IEnumerable<HeroPresetMedia> Superseded => current.Where(row => changedPresets.Contains(row.Preset));
    private IEnumerable<HeroPresetMedia> Preserved => current.Where(row => !changedPresets.Contains(row.Preset));

    public bool HasMedia(HeroDisplayType preset) =>
        (changedPresets.Contains(preset) ? replacements : current).Any(row => row.Preset == preset);

    public IEnumerable<string?> PreviousPaths => Paths(current);
    public IEnumerable<string?> ResultingPaths => Paths(Preserved.Concat(replacements));

    public static async Task<HeroMediaChanges> Prepare(
        int slideId, int userId, HeroMediaPatch patch, IReadOnlyList<HeroPresetMedia> current,
        SlideMediaUploads uploads, CancellationToken cancellationToken)
    {
        var changed = patch.Presets.Keys.ToHashSet();
        var byId = current.ToDictionary(row => row.Id);
        var replacements = new List<HeroPresetMedia>();
        foreach (var (preset, items) in patch.Presets)
        {
            foreach (var (role, draft) in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HeroPresetMedia? previous = null;
                if (draft.Id is int id && (!byId.TryGetValue(id, out previous) ||
                    previous.Preset != preset || previous.Role != role))
                    throw new DomainException("رسانهٔ موردنظر دیگر در این مدل وجود ندارد. فرم را دوباره باز کنید.");

                var desktopImage = await Resolve(draft.DesktopImageFile, draft.RemoveDesktopImage, previous?.DesktopImageUrl, video: false);
                var mobileImage = await Resolve(draft.MobileImageFile, draft.RemoveMobileImage, previous?.MobileImageUrl, video: false);
                var desktopVideo = await Resolve(draft.DesktopVideoFile, draft.RemoveDesktopVideo, previous?.DesktopVideoUrl, video: true);
                var mobileVideo = await Resolve(draft.MobileVideoFile, draft.RemoveMobileVideo, previous?.MobileVideoUrl, video: true);

                var content = new HeroMediaContent(
                    desktopImage, mobileImage, desktopVideo, mobileVideo, draft.LinkUrl,
                    draft.AltFa, draft.AltEn, draft.CaptionFa, draft.CaptionEn,
                    draft.FocalX, draft.FocalY, draft.ScrollStrength, draft.ExtendSections,
                    draft.CopyX, draft.CopyY);
                replacements.Add(HeroPresetMedia.Create(slideId, preset, role, draft.DisplayOrder, content, userId));
            }
        }

        return new HeroMediaChanges(current, changed, replacements);

        async Task<string?> Resolve(int? file, bool remove, string? existing, bool video)
        {
            if (remove) return null;
            if (file is not int index) return existing;
            return video
                ? await uploads.Video(patch.Files[index], cancellationToken, validateSignature: true)
                : await uploads.Image(patch.Files[index]);
        }
    }

    public static Task<List<HeroPresetMedia>> Load(
        IHeroPresetMediaRepository repository, int slideId, CancellationToken cancellationToken) =>
        repository.Query(row => row.SlideId == slideId).ToListAsync(cancellationToken);

    public async Task Store(IHeroPresetMediaRepository repository, int userId, CancellationToken cancellationToken)
    {
        var superseded = Superseded.ToArray();
        foreach (var row in superseded)
            row.Delete(userId);

        // One transaction keeps deletion and replacement atomic. Flush releases the unique
        // slots so two existing items can exchange positions without a uniqueness failure.
        if (superseded.Length > 0)
            await repository.SaveChangesAsync(cancellationToken);

        foreach (var row in replacements)
            await repository.AddAsync(row);
    }

    public static IEnumerable<string?> Paths(IEnumerable<HeroPresetMedia> media) =>
        media.SelectMany(row => new[] { row.DesktopImageUrl, row.MobileImageUrl, row.DesktopVideoUrl, row.MobileVideoUrl });
}