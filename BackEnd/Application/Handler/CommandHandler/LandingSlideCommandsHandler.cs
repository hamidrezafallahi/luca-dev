using OnlineShop.Domain.Common;
using Application.Commands;
using Application.Common;
using Application.Common.Interfaces;
using Common;
using Domain.Interfaces;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Enums;
using Services.Services.Uploader.DTO;

public class SlideCommandHandler(
        ISlideRepository _slideRepository,
        IHeroSlideItemRepository _heroItemRepository,
        IHttpContextAccessor _accessor,
        IUploaderService _uploaderService,
        IUnitOfWork _unitOfWork) :
    IRequestHandler<CreateSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<UpdateSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<ActiveSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<DeleteSlideCommand, ServiceResult<IdDto>>,
    IRequestHandler<SetHeroBannerCommand, ServiceResult<IdDto>>
{
    public async Task<ServiceResult<IdDto>> Handle(CreateSlideCommand request, CancellationToken cancellationToken)
    {
        var userId = _accessor.HttpContext.GetUserId();
        if (userId == null)
            return ServiceResult<IdDto>.Unauthorized();

        if (request.BannerUrl is null || request.BannerUrl.Length == 0)
            return ServiceResult<IdDto>.Failed("انتخاب تصویر بنر الزامی است");

        if (string.IsNullOrWhiteSpace(request.FirstUrl))
            return ServiceResult<IdDto>.Failed("آدرس صفحه مربوط به بنر الزامی است");

        if (!HeroDisplayTypeCodec.TryParse(request.HeroDisplayType, out var displayType, out _))
            return ServiceResult<IdDto>.Failed("نوع نمایش هیرو نامعتبر است");

        if (!HeroDisplayTypeCodec.TryParseItemIds(request.HeroItemSlideIds, out var companionIds, out var companionsProvided))
            return ServiceResult<IdDto>.Failed("فهرست بنرهای همراه نامعتبر است");

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);

        try
        {
            var slide = Slide.Create(
                userId.Value,
                request.FirstUrl,
                request.SecondUrl,
                request.BannerTitle,
                request.BannerDescription,
                request.SecondUrlTextFa,
                request.SecondUrlTextEn,
                request.TitleOpacity
            );

            await _slideRepository.AddAsync(slide);
            await _slideRepository.SaveChangesAsync(cancellationToken);

            var uploadDto = new UploadDTO
            {
                File = request.BannerUrl,
                Path = UploadPaths.LandingSlides(slide.Id)
            };

            var bannerUrl = await _uploaderService.UploadAsWebp(uploadDto);
            if (!UploadPaths.IsStoredPath(bannerUrl))
                return ServiceResult<IdDto>.Failed("آپلود تصویر بنر ناموفق بود");

            string? videoPath = null;
            if (request.VideoUrl is not null && request.VideoUrl.Length > 0)
            {
                videoPath = await _uploaderService.UploadVideo(new UploadDTO
                {
                    File = request.VideoUrl,
                    Path = UploadPaths.LandingSlides(slide.Id)
                });
                if (!UploadPaths.IsStoredPath(videoPath))
                    return ServiceResult<IdDto>.Failed("آپلود ویدیو ناموفق بود (فقط mp4/webm تا ۳۰ مگابایت)");
            }

            slide.Update(userId.Value, bannerUrl, null, null, null, null, videoPath);

            var mobileBanner = await UploadImageIfAny(request.MobileBannerUrl, slide.Id);
            if (request.MobileBannerUrl is { Length: > 0 } && mobileBanner is null)
                return ServiceResult<IdDto>.Failed("آپلود پوستر موبایل ناموفق بود");

            var mobileVideo = await UploadVideoIfAny(request.MobileVideoUrl, slide.Id);
            if (request.MobileVideoUrl is { Length: > 0 } && mobileVideo is null)
                return ServiceResult<IdDto>.Failed("آپلود ویدیوی موبایل ناموفق بود (فقط mp4/webm تا ۳۰ مگابایت)");

            slide.SetMobileMedia(userId.Value, mobileBanner, mobileVideo);
            slide.SetHeroDisplayType(displayType, userId.Value);

            var companionError = await ApplyCompanionsAndValidate(
                slide, displayType, companionsProvided ? companionIds : [], userId.Value, replaceCompanions: companionsProvided || HeroSlideRules.NeedsCompanions(displayType), cancellationToken);
            if (companionError is not null)
                return ServiceResult<IdDto>.Failed(companionError);

            await _slideRepository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ServiceResult<IdDto>.Ok(new IdDto { Id = slide.Id });
        }
        catch (DomainException ex)
        {
            return ServiceResult<IdDto>.Failed(ex.Message);
        }
    }

    public async Task<ServiceResult<IdDto>> Handle(UpdateSlideCommand request, CancellationToken cancellationToken)
    {
        var userId = _accessor.HttpContext.GetUserId();
        if (userId == null)
            return ServiceResult<IdDto>.Unauthorized();

        var slide = await _slideRepository.GetByIdAsync(request.Id);
        if (slide == null)
            return ServiceResult<IdDto>.Failed("اسلاید موردنظر پیدا نشد.");

        if (!HeroDisplayTypeCodec.TryParse(request.HeroDisplayType, out var parsedType, out var typeProvided))
            return ServiceResult<IdDto>.Failed("نوع نمایش هیرو نامعتبر است");

        if (!HeroDisplayTypeCodec.TryParseItemIds(request.HeroItemSlideIds, out var companionIds, out var companionsProvided))
            return ServiceResult<IdDto>.Failed("فهرست بنرهای همراه نامعتبر است");

        var filesBefore = new[] { slide.BannerUrl, slide.VideoUrl, slide.MobileBannerUrl, slide.MobileVideoUrl };

        string? bannerUrl = null;
        if (request.BannerUrl is not null && request.BannerUrl.Length > 0)
        {
            var uploadDto = new UploadDTO
            {
                File = request.BannerUrl,
                Path = UploadPaths.LandingSlides(slide.Id)
            };

            bannerUrl = await _uploaderService.UploadAsWebp(uploadDto);
            if (!UploadPaths.IsStoredPath(bannerUrl))
                return ServiceResult<IdDto>.Failed("آپلود تصویر بنر ناموفق بود");
        }

        string? videoPath = null;
        if (request.RemoveVideo && !string.IsNullOrWhiteSpace(slide.VideoUrl))
            slide.ClearVideo(userId.Value);
        if (request.VideoUrl is not null && request.VideoUrl.Length > 0)
        {
            videoPath = await _uploaderService.UploadVideo(new UploadDTO
            {
                File = request.VideoUrl,
                Path = UploadPaths.LandingSlides(slide.Id)
            });
            if (!UploadPaths.IsStoredPath(videoPath))
                return ServiceResult<IdDto>.Failed("آپلود ویدیو ناموفق بود (فقط mp4/webm تا ۳۰ مگابایت)");
        }

        var folder = UploadPaths.LandingSlides(slide.Id);
        if (request.RemoveMobileBanner && !string.IsNullOrWhiteSpace(slide.MobileBannerUrl))
            slide.ClearMobileBanner(userId.Value);
        if (request.RemoveMobileVideo && !string.IsNullOrWhiteSpace(slide.MobileVideoUrl))
            slide.ClearMobileVideo(userId.Value);

        string? newMobileBanner = null;
        if (request.MobileBannerUrl is { Length: > 0 })
        {
            newMobileBanner = await UploadImageIfAny(request.MobileBannerUrl, slide.Id);
            if (newMobileBanner is null)
                return ServiceResult<IdDto>.Failed("آپلود پوستر موبایل ناموفق بود");
        }

        string? newMobileVideo = null;
        if (request.MobileVideoUrl is { Length: > 0 })
        {
            newMobileVideo = await UploadVideoIfAny(request.MobileVideoUrl, slide.Id);
            if (newMobileVideo is null)
                return ServiceResult<IdDto>.Failed("آپلود ویدیوی موبایل ناموفق بود (فقط mp4/webm تا ۳۰ مگابایت)");
        }

        slide.SetMobileMedia(userId.Value, newMobileBanner, newMobileVideo);

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            slide.Update(
             userId.Value,
             bannerUrl,
             request.FirstUrl,
             request.SecondUrl,
             request.BannerTitle,
             request.BannerDescription,
             videoPath,
             request.SecondUrlTextFa,
             request.SecondUrlTextEn,
             request.TitleOpacity
            );

            var displayType = typeProvided ? parsedType : slide.HeroDisplayType;
            if (typeProvided)
                slide.SetHeroDisplayType(displayType, userId.Value);

            var companionError = await ApplyCompanionsAndValidate(
                slide,
                displayType,
                companionIds,
                userId.Value,
                replaceCompanions: companionsProvided,
                cancellationToken);
            if (companionError is not null)
                return ServiceResult<IdDto>.Failed(companionError);

            await _slideRepository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DomainException ex)
        {
            return ServiceResult<IdDto>.Failed(ex.Message);
        }

        var filesKept = new[] { slide.BannerUrl, slide.VideoUrl, slide.MobileBannerUrl, slide.MobileVideoUrl };
        foreach (var file in filesBefore.Except(filesKept).Where(f => !string.IsNullOrWhiteSpace(f)))
            await _uploaderService.DeleteStoredFile(file, folder);

        return ServiceResult<IdDto>.Ok(new IdDto { Id = slide.Id });
    }

    public async Task<ServiceResult<IdDto>> Handle(ActiveSlideCommand request, CancellationToken cancellationToken)
    {
        var userId = _accessor.HttpContext.GetUserId();
        if (userId == null)
            return ServiceResult<IdDto>.Unauthorized();

        var slide = await _slideRepository.GetByIdAsync(request.Id);
        if (slide == null)
            return ServiceResult<IdDto>.Failed("اسلاید پیدا نشد");

        if (request.IsActive)
        {
            var error = await ValidateStoredPreset(slide, cancellationToken);
            if (error is not null)
                return ServiceResult<IdDto>.Failed(error);
        }

        slide.SetActive(request.IsActive, userId.Value);
        await _slideRepository.SaveChangesAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = slide.Id });
    }

    public async Task<ServiceResult<IdDto>> Handle(DeleteSlideCommand request, CancellationToken cancellationToken)
    {
        var userId = _accessor.HttpContext.GetUserId();
        if (userId == null)
            return ServiceResult<IdDto>.Unauthorized();

        var slide = await _slideRepository.GetByIdAsync(request.Id);
        if (slide == null)
            return ServiceResult<IdDto>.Failed("اسلاید پیدا نشد");

        await _uploaderService.DeleteStoredFile(
            slide.BannerUrl,
            UploadPaths.LandingSlides(slide.Id));

        foreach (var stored in new[] { slide.VideoUrl, slide.MobileBannerUrl, slide.MobileVideoUrl })
        {
            if (!string.IsNullOrWhiteSpace(stored))
                await _uploaderService.DeleteStoredFile(stored, UploadPaths.LandingSlides(slide.Id));
        }

        var related = await _heroItemRepository
            .Query(i => i.HeroSlideId == slide.Id || i.ItemSlideId == slide.Id)
            .ToListAsync(cancellationToken);
        foreach (var item in related)
            item.Delete(userId.Value);

        slide.Delete(userId.Value);
        await _slideRepository.SaveChangesAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = slide.Id });
    }

    private async Task<string?> UploadImageIfAny(IFormFile? file, int slideId)
    {
        if (file is not { Length: > 0 }) return null;
        var stored = await _uploaderService.UploadAsWebp(new UploadDTO
        {
            File = file,
            Path = UploadPaths.LandingSlides(slideId)
        });
        return UploadPaths.IsStoredPath(stored) ? stored : null;
    }

    private async Task<string?> UploadVideoIfAny(IFormFile? file, int slideId)
    {
        if (file is not { Length: > 0 }) return null;
        var stored = await _uploaderService.UploadVideo(new UploadDTO
        {
            File = file,
            Path = UploadPaths.LandingSlides(slideId)
        });
        return UploadPaths.IsStoredPath(stored) ? stored : null;
    }

    public async Task<ServiceResult<IdDto>> Handle(SetHeroBannerCommand request, CancellationToken cancellationToken)
    {
        var userId = _accessor.HttpContext.GetUserId();
        if (userId == null)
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
            slide.SetHero(slide.Id == request.Id, userId.Value);

        await _slideRepository.SaveChangesAsync(cancellationToken);
        return ServiceResult<IdDto>.Ok(new IdDto { Id = request.Id });
    }

    private async Task<string?> ValidateStoredPreset(Slide slide, CancellationToken cancellationToken)
    {
        IReadOnlyList<Slide> companions = [];
        if (HeroSlideRules.NeedsCompanions(slide.HeroDisplayType))
        {
            var loaded = await LoadCompanions(slide.Id, cancellationToken);
            if (loaded.error is not null) return loaded.error;
            companions = loaded.slides;
        }
        return HeroSlideRules.Validate(slide, slide.HeroDisplayType, companions);
    }

    private async Task<string?> ApplyCompanionsAndValidate(
        Slide slide,
        HeroDisplayType displayType,
        int[]? companionIds,
        int userId,
        bool replaceCompanions,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Slide> companions;
        if (replaceCompanions)
        {
            var ids = companionIds ?? [];
            var loaded = await LoadSlidesInOrder(ids, cancellationToken);
            if (loaded.error is not null) return loaded.error;
            companions = loaded.slides;
            var replaceError = await ReplaceCompanions(slide.Id, ids, userId, cancellationToken);
            if (replaceError is not null) return replaceError;
        }
        else if (HeroSlideRules.NeedsCompanions(displayType))
        {
            var loaded = await LoadCompanions(slide.Id, cancellationToken);
            if (loaded.error is not null) return loaded.error;
            companions = loaded.slides;
        }
        else
        {
            companions = [];
        }

        return HeroSlideRules.Validate(slide, displayType, companions);
    }

    private async Task<(IReadOnlyList<Slide> slides, string? error)> LoadCompanions(int heroSlideId, CancellationToken cancellationToken)
    {
        var rows = await _heroItemRepository
            .Query(i => i.HeroSlideId == heroSlideId)
            .OrderBy(i => i.DisplayOrder)
            .ToListAsync(cancellationToken);
        return await LoadSlidesInOrder(rows.Select(r => r.ItemSlideId).ToArray(), cancellationToken);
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

    private async Task<string?> ReplaceCompanions(int heroSlideId, int[] ids, int userId, CancellationToken cancellationToken)
    {
        var existing = await _heroItemRepository
            .Query(i => i.HeroSlideId == heroSlideId)
            .ToListAsync(cancellationToken);
        foreach (var row in existing)
            row.Delete(userId);
        if (existing.Count > 0)
            await _heroItemRepository.SaveChangesAsync(cancellationToken);

        for (var i = 0; i < ids.Length; i++)
        {
            try
            {
                await _heroItemRepository.AddAsync(HeroSlideItem.Create(heroSlideId, ids[i], i + 1, userId));
            }
            catch (DomainException ex)
            {
                return ex.Message;
            }
        }

        if (ids.Length > 0)
            await _heroItemRepository.SaveChangesAsync(cancellationToken);
        return null;
    }
}
