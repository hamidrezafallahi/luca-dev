using Application.Common;
using Application.Dtos;
using Application.Queries;
using Common;
using Domain.Interfaces;
using MediatR;
using OnlineShop.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;

public class GetLandingSlideQueryHandler(ISlideRepository _repo, IHeroSlideItemRepository _items, IEntityConfigRepository _configRepo)
    : IRequestHandler<GetAllLandingSlidesQuery, ServiceResult<ListDto<LandingSliderDto>>>,
    IRequestHandler<GetLandingSlideByIdQuery, ServiceResult<LandingSliderDto>>,
    IRequestHandler<GetLandingSlideQuery, ServiceResult<IEnumerable<LandingSliderDto>>>
{
    public async Task<ServiceResult<ListDto<LandingSliderDto>>> Handle(GetAllLandingSlidesQuery request, CancellationToken cancellationToken)
    {
        int pageNumber = request.page ?? 1;
        int pageSize = request.pageSize ?? 10;
        IQueryable<Slide> query;

        if (!request.OnlyActives.HasValue || request.OnlyActives == false)
        {
            query = _repo.Query();
        }
        else
        {
            query = _repo.Query(b => b.IsActive);
        }
        int totalCount = await query.CountAsync(cancellationToken);
        var pagedEntity = await query
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        var dtos = await MapSlides(pagedEntity, cancellationToken);
        dynamic? config = null;

        if (request.ByConfig == true)
        {
            config = await _configRepo.GetByEntityNameAsync("landing");
        }

        var resultDto = new ListDto<LandingSliderDto>
        {
            Records = dtos,
            ColumnsJson = config?.ColumnsJson,
            ActionsJson = config?.ActionsJson,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize,
        };

        return ServiceResult<ListDto<LandingSliderDto>>.Ok(resultDto);
    }

    public async Task<ServiceResult<LandingSliderDto>> Handle(GetLandingSlideByIdQuery request, CancellationToken cancellationToken)
    {
        var entity = await _repo.GetByIdAsync(request.Id);
        if (entity == null)
            return ServiceResult<LandingSliderDto?>.Failed("اسلاید موردنظر پیدا نشد.");
        var dtos = await MapSlides([entity], cancellationToken);
        return ServiceResult<LandingSliderDto?>.Ok(dtos[0]);
    }

    public async Task<ServiceResult<IEnumerable<LandingSliderDto>>> Handle(GetLandingSlideQuery request, CancellationToken cancellationToken)
    {
        IQueryable<Slide> query;

        if (!request.OnlyActives.HasValue || request.OnlyActives == false)
        {
            query = _repo.Query();
        }
        else
        {
            query = _repo.Query(b => b.IsActive);
        }

        var slides = await query.ToListAsync(cancellationToken);
        var dtos = await MapSlides(slides, cancellationToken);
        return ServiceResult<IEnumerable<LandingSliderDto>>.Ok(dtos);
    }

    private async Task<List<LandingSliderDto>> MapSlides(IReadOnlyList<Slide> slides, CancellationToken cancellationToken)
    {
        var ids = slides.Select(s => s.Id).ToList();
        var items = ids.Count == 0
            ? []
            : await _items.Query(i => ids.Contains(i.HeroSlideId))
                .OrderBy(i => i.DisplayOrder)
                .ToListAsync(cancellationToken);
        var grouped = items
            .GroupBy(i => i.HeroSlideId)
            .ToDictionary(g => g.Key, g => g.Select(i => i.ItemSlideId).ToArray());

        return slides.Select(entity => new LandingSliderDto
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
            HeroItemSlideIds = grouped.TryGetValue(entity.Id, out var companionIds) ? companionIds : [],
        }).ToList();
    }
}
