using Application.Dtos;
using Common;
using MediatR;

namespace Application.Queries
{
    public class GetAllLandingSlidesQuery : BaseListDto, IRequest<ServiceResult<ListDto<LandingSliderDto>>> {}
    public class GetLandingSlideByIdQuery : IRequest<ServiceResult<LandingSliderDto>>
    {
        public int Id { get; set; }
    }
    public sealed record GetLandingSlideQuery : IRequest<ServiceResult<IEnumerable<LandingSliderDto>>>;


}
