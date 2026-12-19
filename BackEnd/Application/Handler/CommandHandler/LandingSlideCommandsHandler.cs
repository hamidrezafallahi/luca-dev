using OnlineShop.Domain.Common;
using Application.Commands;
using Application.Common;
using Application.Common.IndexNow;
using Application.Common.Interfaces;
using Common;
using Domain.Interfaces;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;

public class SlideCommandHandler(
        ISlideRepository _slideRepository,
        IHeroSlideItemRepository _heroItemRepository,
        IHeroPresetMediaRepository _heroMediaRepository,
        IHttpContextAccessor _accessor,
        IUploaderService _uploaderService,
        IUnitOfWork _unitOfWork,
        IIndexNowNotifier? _indexNow = null) :
    IRequestHandler<CreateSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<UpdateSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<ActiveSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<DeleteSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<SetHeroBannerCommand, ServiceResult<IdDto>>
{
    public async Task<ServiceResult<IdDto>> Handle(CreateSlideCommand request, CancellationToken cancellationToken)
    {
        if (_accessor.HttpContext.GetUserId() is not int userId)
            return ServiceResult<IdDto>.Unauthorized();

        if (request.BannerUrl is null || request.BannerUrl.Length == 0)
            return ServiceResult<IdDto>.Failed("انتخاب تصویر بنر الزامی است");

        if (!HeroDisplayTypeCodec.TryParse(request.HeroDisplayType, out var displayType, out _))
            return ServiceResult<IdDto>.Failed("نوع نمایش هیرو نامعتبر است");

        if (!HeroDisplayTypeCodec.TryParseItemIds(request.HeroItemSlideIds, out var companionIds, out _))
            return ServiceResult<IdDto>.Failed("فهرست بنرهای همراه نامعتبر است");

        SlideMediaUploads? uploads = null;
        var committing = false;
        try
        {
            var patch = HeroMediaPatch.Parse(request.HeroMedia, request.HeroMediaFiles);
            var slide = Slide.Create(userId, request.FirstUrl, request.SecondUrl, request.BannerTitle,
                request.BannerDescription, request.SecondUrlTextFa, request.SecondUrlTextEn, request.TitleOpacity);

            await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
            await _slideRepository.AddAsync(slide);
            await _slideRepository.SaveChangesAsync(cancellationToken);

            uploads = new SlideMediaUploads(_uploaderService, slide.Id);
            var banner = await uploads.Image(request.BannerUrl);
            var video = await uploads.Video(request.VideoUrl, cancellationToken);
            var mobileBanner = await uploads.Image(request.MobileBannerUrl);
            var mobileVideo = await uploads.Video(request.MobileVideoUrl, cancellationToken);

            slide.Update(userId, banner, null, null, null, null, video);
            slide.SetMobileMedia(userId, mobileBanner, mobileVideo);
            slide.SetHeroDisplayType(displayType, userId);

            var media = await HeroMediaChanges.Prepare(slide.Id, userId, patch, [], uploads, cancellationToken);
            var error = await ValidateAndApplyCompanions(slide, companionIds, userId, media.HasMedia(displayType),
                requireLayeredParallax: true, cancellationToken);
            if (error is not null)
                return ServiceResult<IdDto>.Failed(error);

            await media.Store(_heroMediaRepository, userId, cancellationToken);
            await _slideRepository.SaveChangesAsync(cancellationToken);
            committing = true;
            await transaction.CommitAsync(cancellationToken);
            return await Success(slide.Id, cancellationToken);
        }
        catch (DomainException ex)
        {
            return ServiceResult<IdDto>.Failed(ex.Message);
        }
        finally
        {
            if (!committing && uploads is not null)
                await uploads.Discard();
        }
    }

    public async Task<ServiceResult<IdDto>> Handle(UpdateSlideCommand request, CancellationToken cancellationToken)
    {
        if (_accessor.HttpContext.GetUserId() is not int userId)
            return ServiceResult<IdDto>.Unauthorized();

        var slide = await _slideRepository.GetByIdAsync(request.Id);
        if (slide is null)
            return ServiceResult<IdDto>.Failed("اسلاید موردنظر پیدا نشد.");

        if (!HeroDisplayTypeCodec.TryParse(request.HeroDisplayType, out var parsedType, out var typeProvided))
            return ServiceResult<IdDto>.Failed("نوع نمایش هیرو نامعتبر است");

        if (!HeroDisplayTypeCodec.TryParseItemIds(request.HeroItemSlideIds, out var companionIds, out _))
            return ServiceResult<IdDto>.Failed("فهرست بنرهای همراه نامعتبر است");

        var previousType = slide.HeroDisplayType;
        var filesBefore = LegacyPaths(slide);
        var uploads = new SlideMediaUploads(_uploaderService, slide.Id);
        var committing = false;
        try
        {
            var patch = HeroMediaPatch.Parse(request.HeroMedia, request.HeroMediaFiles);
            var banner = await uploads.Image(request.BannerUrl);
            var video = await uploads.Video(request.VideoUrl, cancellationToken);
            var mobileBanner = await uploads.Image(request.MobileBannerUrl);
            var mobileVideo = await uploads.Video(request.MobileVideoUrl, cancellationToken);

            await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
            if (request.RemoveVideo) slide.ClearVideo(userId);
            if (request.RemoveMobileBanner) slide.ClearMobileBanner(userId);
            if (request.RemoveMobileVideo) slide.ClearMobileVideo(userId);
            slide.SetMobileMedia(userId, mobileBanner, mobileVideo);
            slide.Update(userId, banner, request.FirstUrl, request.SecondUrl, request.BannerTitle,
                request.BannerDescription, video, request.SecondUrlTextFa, request.SecondUrlTextEn, request.TitleOpacity);
            if (typeProvided)
                slide.SetHeroDisplayType(parsedType, userId);

            // Lock the parent while validating and replacing owned slots, so a concurrent
            // update of this Slide cannot interleave with replacement of the same preset.
            await _slideRepository.SaveChangesAsync(cancellationToken);
            var current = slide.HeroDisplayType != HeroDisplayType.Legacy || patch.Presets.Count != 0
                ? await HeroMediaChanges.Load(_heroMediaRepository, slide.Id, cancellationToken)
                : [];
            var media = await HeroMediaChanges.Prepare(slide.Id, userId, patch, current, uploads, cancellationToken);
            // V1 parallax rows can still be edited and activated using their existing media.
            var requireLayers = previousType != slide.HeroDisplayType || patch.Presets.ContainsKey(HeroDisplayType.Parallax);
            var error = await ValidateAndApplyCompanions(slide, companionIds, userId,
                media.HasMedia(slide.HeroDisplayType), requireLayers, cancellationToken);
            if (error is not null)
                return ServiceResult<IdDto>.Failed(error);

            await media.Store(_heroMediaRepository, userId, cancellationToken);
            await _slideRepository.SaveChangesAsync(cancellationToken);
            committing = true;
            await transaction.CommitAsync(cancellationToken);

            await uploads.RemoveReplaced(filesBefore.Concat(media.PreviousPaths),
                LegacyPaths(slide).Concat(media.ResultingPaths));
            return await Success(slide.Id, cancellationToken);
        }
        catch (DomainException ex)
        {
            return ServiceResult<IdDto>.Failed(ex.Message);
        }
        finally
        {
            if (!committing)
                await uploads.Discard();
        }
    }

    public async Task<ServiceResult<IdDto>> Handle(ActiveSlideCommand request, CancellationToken cancellationToken)
    {
        if (_accessor.HttpContext.GetUserId() is not int userId)
            return ServiceResult<IdDto>.Unauthorized();

        var slide = await _slideRepository.GetByIdAsync(request.Id);
        if (slide is null)
            return ServiceResult<IdDto>.Failed("اسلاید پیدا نشد");

        if (request.IsActive)
        {
            var error = await ValidateStoredPreset(slide, cancellationToken);
            if (error is not null)
                return ServiceResult<IdDto>.Failed(error);
        }

        slide.SetActive(request.IsActive, userId);
        await _slideRepository.SaveChangesAsync(cancellationToken);
        return await Success(slide.Id, cancellationToken);
    }

    public async Task<ServiceResult<IdDto>> Handle(DeleteSlideCommand request, CancellationToken cancellationToken)
    {
        if (_accessor.HttpContext.GetUserId() is not int userId)
            return ServiceResult<IdDto>.Unauthorized();

        var slide = await _slideRepository.GetByIdAsync(request.Id);
        if (slide is null)
            return ServiceResult<IdDto>.Failed("اسلاید پیدا نشد");

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        slide.Delete(userId);
        await _slideRepository.SaveChangesAsync(cancellationToken);

        var related = await _heroItemRepository
            .Query(i => i.HeroSlideId == slide.Id || i.ItemSlideId == slide.Id)
            .ToListAsync(cancellationToken);
        foreach (var item in related)
            item.Delete(userId);

        var media = await HeroMediaChanges.Load(_heroMediaRepository, slide.Id, cancellationToken);
        foreach (var item in media)
            item.Delete(userId);

        await _slideRepository.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await new SlideMediaUploads(_uploaderService, slide.Id)
            .RemoveReplaced(LegacyPaths(slide).Concat(HeroMediaChanges.Paths(media)), []);
        return await Success(slide.Id, cancellationToken);
    }

    public async Task<ServiceResult<IdDto>> Handle(SetHeroBannerCommand request, CancellationToken cancellationToken)
    {
        if (_accessor.HttpContext.GetUserId() is not int userId)
            return ServiceResult<IdDto>.Unauthorized();

        var target = await _slideRepository.GetByIdAsync(request.Id);
        if (target is null || !target.IsActive)
            return ServiceResult<IdDto>.Failed("اسلاید فعال یافت نشد");

        var error = await ValidateStoredPreset(target, cancellationToken);
        if (error is not null)
            return ServiceResult<IdDto>.Failed(error);

        var slides = await _slideRepository.Query(s => s.IsActive).ToListAsync(cancellationToken);
        if (!slides.Any())
            return ServiceResult<IdDto>.Failed("اسلایدی یافت نشد");

        foreach (var slide in slides)
            slide.SetHero(slide.Id == request.Id, userId);

        await _slideRepository.SaveChangesAsync(cancellationToken);
        return await Success(request.Id, cancellationToken);
    }

    private async Task<string?> ValidateStoredPreset(Slide slide, CancellationToken cancellationToken)
    {
        var preset = slide.HeroDisplayType;
        var hasMedia = preset != HeroDisplayType.Legacy && await _heroMediaRepository
            .Query(item => item.SlideId == slide.Id && item.Preset == preset)
            .AnyAsync(cancellationToken);

        return await ValidatePreset(slide, hasMedia, requireLayeredParallax: false, null, cancellationToken);
    }

    private async Task<string?> ValidateAndApplyCompanions(
        Slide slide, int[]? companionIds, int userId, bool hasMedia, bool requireLayeredParallax,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Slide>? companions = null;
        if (companionIds is not null)
        {
            if (companionIds.Length > HeroSlideItem.MaxDisplayOrder)
                return "تعداد بنرهای همراه نباید بیش از ۷ باشد.";

            var loaded = await LoadSlidesInOrder(companionIds, cancellationToken);
            if (loaded.error is not null) return loaded.error;
            companions = loaded.slides;
            if (companions.Count > 0)
            {
                var error = HeroSlideRules.ValidateCompanions(slide.Id, companions);
                if (error is not null) return error;
            }
        }

        var validation = await ValidatePreset(slide, hasMedia, requireLayeredParallax, companions, cancellationToken);
        if (validation is not null || companionIds is null)
            return validation;

        var existing = await _heroItemRepository
            .Query(i => i.HeroSlideId == slide.Id)
            .ToListAsync(cancellationToken);
        foreach (var row in existing)
            row.Delete(userId);
        if (existing.Count > 0)
            await _heroItemRepository.SaveChangesAsync(cancellationToken);

        for (var i = 0; i < companionIds.Length; i++)
            await _heroItemRepository.AddAsync(HeroSlideItem.Create(slide.Id, companionIds[i], i + 1, userId));

        return null;
    }

    private async Task<string?> ValidatePreset(
        Slide slide, bool hasMedia, bool requireLayeredParallax, IReadOnlyList<Slide>? companions,
        CancellationToken cancellationToken)
    {
        var preset = slide.HeroDisplayType;
        if (preset == HeroDisplayType.Parallax && requireLayeredParallax && !hasMedia)
            return "پارالاکس به یک تصویر پس‌زمینه و دو یا سه لایه نیاز دارد.";

        if (hasMedia && preset is HeroDisplayType.Video or HeroDisplayType.Carousel or HeroDisplayType.Marquee)
            return null;

        if (HeroSlideRules.NeedsCompanions(preset) && companions is null)
        {
            var ids = await _heroItemRepository
                .Query(i => i.HeroSlideId == slide.Id)
                .OrderBy(i => i.DisplayOrder)
                .Select(i => i.ItemSlideId)
                .ToArrayAsync(cancellationToken);
            var loaded = await LoadSlidesInOrder(ids, cancellationToken);
            if (loaded.error is not null) return loaded.error;
            companions = loaded.slides;
        }

        return HeroSlideRules.Validate(slide, preset, companions ?? []);
    }

    private async Task<(IReadOnlyList<Slide> slides, string? error)> LoadSlidesInOrder(int[] ids, CancellationToken cancellationToken)
    {
        if (ids.Length == 0) return ([], null);
        var found = await _slideRepository.Query(s => ids.Contains(s.Id)).ToListAsync(cancellationToken);
        var byId = found.ToDictionary(s => s.Id);
        var ordered = new List<Slide>(ids.Length);
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var slide))
                return ([], "بنر همراه پیدا نشد یا حذف شده است");
            ordered.Add(slide);
        }

        return (ordered, null);
    }

    private static string[] LegacyPaths(Slide slide) =>
        [slide.BannerUrl, slide.VideoUrl, slide.MobileBannerUrl, slide.MobileVideoUrl];

    private async Task<ServiceResult<IdDto>> Success(int id, CancellationToken cancellationToken)
    {
        await IndexNowPaths.NotifyAsync(_indexNow, cancellationToken, IndexNowPaths.Home);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = id });
    }
}