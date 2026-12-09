using Application.Common;
using Application.Dtos;
using Application.Queries;
using Common;
using Domain.Interfaces;
using MediatR;
using OnlineShop.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;

public class GetLandingSlideQueryHandler(
    ISlideRepository slides,
    IHeroSlideItemRepository companions,
    IHeroPresetMediaRepository media,
    IEntityConfigRepository configs)
    : IRequestHandler<GetAllLandingSlidesQuery, ServiceResult<ListDto<LandingSliderDto>>>,
    IRequestHandler<GetLandingSlideByIdQuery, ServiceResult<LandingSliderDto>>,
    IRequestHandler<GetLandingSlideQuery, ServiceResult<IEnumerable<LandingSliderDto>>>
{
    public async Task<ServiceResult<ListDto<LandingSliderDto>>> Handle(
        GetAllLandingSlidesQuery request, CancellationToken cancellationToken)
    {
        var pageNumber = request.page ?? 1;
        var pageSize = request.pageSize ?? 10;
        var query = (request.OnlyActives == true ? slides.Query(s => s.IsActive) : slides.Query()).AsNoTracking();

        var totalCount = await query.CountAsync(cancellationToken);
        var paged = await query.OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        var items = await MapSlides(paged, includeMedia: false, publicOnly: false, cancellationToken);
        var config = request.ByConfig == true ? await configs.GetByEntityNameAsync("landing") : null;

        return ServiceResult<ListDto<LandingSliderDto>>.Ok(new ListDto<LandingSliderDto>
        {
            Records = items,
            ColumnsJson = config?.ColumnsJson,
            ActionsJson = config?.ActionsJson,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize,
        });
    }

    public async Task<ServiceResult<LandingSliderDto>> Handle(
        GetLandingSlideByIdQuery request, CancellationToken cancellationToken)
    {
        var entity = await slides.Query(s => s.Id == request.Id).AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (entity is null)
            return ServiceResult<LandingSliderDto>.Failed("اسلاید موردنظر پیدا نشد.");

        var items = await MapSlides([entity], includeMedia: true, publicOnly: false, cancellationToken);
        return ServiceResult<LandingSliderDto>.Ok(items[0]);
    }

    public async Task<ServiceResult<IEnumerable<LandingSliderDto>>> Handle(
        GetLandingSlideQuery request, CancellationToken cancellationToken)
    {
        var entities = await slides.Query(s => s.IsActive).AsNoTracking()
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);
        var items = await MapSlides(entities, includeMedia: true, publicOnly: true, cancellationToken);
        return ServiceResult<IEnumerable<LandingSliderDto>>.Ok(items);
    }

    private async Task<List<LandingSliderDto>> MapSlides(
        IReadOnlyList<Slide> entities, bool includeMedia, bool publicOnly, CancellationToken cancellationToken)
    {
        if (entities.Count == 0) return [];

        var ids = entities.Select(s => s.Id).ToArray();
        var companionQuery = companions.Query(i => ids.Contains(i.HeroSlideId)).AsNoTracking();
        if (publicOnly)
            companionQuery = companionQuery.Where(i => ids.Contains(i.ItemSlideId));

        var companionRows = await companionQuery.OrderBy(i => i.DisplayOrder)
            .Select(i => new { i.HeroSlideId, i.ItemSlideId })
            .ToListAsync(cancellationToken);
        var companionIds = companionRows.ToLookup(i => i.HeroSlideId, i => i.ItemSlideId);

        List<HeroPresetMedia> rows = [];
        if (includeMedia)
        {
            var mediaQuery = media.Query(i => ids.Contains(i.SlideId)).AsNoTracking();
            if (publicOnly)
            {
                mediaQuery = from item in mediaQuery
                    join slide in slides.Query(s => s.IsActive).AsNoTracking() on item.SlideId equals slide.Id
                    where item.Preset == slide.HeroDisplayType
                    select item;
            }

            rows = await mediaQuery.OrderBy(i => i.Preset).ThenBy(i => i.Role).ThenBy(i => i.DisplayOrder)
                .ToListAsync(cancellationToken);
        }
        var presetMedia = rows.ToLookup(i => i.SlideId, HeroMediaItemDto.FromEntity);

        return entities.Select(entity => new LandingSliderDto
        {
            Id = entity.Id,
            BannerUrl = entity.BannerUrl,
            FirstUrl = entity.FirstUrl,
            SecondUrl = entity.SecondUrl,
            SecondUrlTextFa = entity.SecondUrlTextFa,
            SecondUrlTextEn = entity.SecondUrlTextEn,
            TitleOpacity = entity.TitleOpacity,
            VideoUrl = entity.VideoUrl,
            MobileBannerUrl = entity.MobileBannerUrl,
            MobileVideoUrl = entity.MobileVideoUrl,
            BannerTitle = entity.BannerTitle,
            BannerDescription = entity.BannerDescription,
            IsActive = entity.IsActive,
            IsHero = entity.IsHero,
            HeroDisplayType = HeroDisplayTypeCodec.ToApi(entity.HeroDisplayType),
            HeroItemSlideIds = companionIds[entity.Id].ToArray(),
            HeroMedia = presetMedia[entity.Id].ToArray(),
        }).ToList();
    }
}
