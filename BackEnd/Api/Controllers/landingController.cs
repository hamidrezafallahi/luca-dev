using Api.Controllers;
using Application.Commands;
using Application.Dtos;
using Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "SuperAdmin,Admin,ContentEditor")]
public class LandingController(IMediator mediator) : BaseController
{
    // A single save can contain both responsive video variants and their posters.
    private const long MaxLandingRequestBytes = 80L * 1024 * 1024;

    [HttpGet]
    public async Task<ActionResult<ListDto<LandingSliderDto>>> GetLandings(
        [FromQuery] GetAllLandingSlidesQuery query, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(query, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<LandingSliderDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetLandingSlideByIdQuery { Id = id }, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        return Ok(result);
    }

    [HttpGet("slide")]
    [AllowAnonymous]
    public async Task<ActionResult<IEnumerable<LandingSliderDto>>> GetSlides(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetLandingSlideQuery(), cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [RequestSizeLimit(MaxLandingRequestBytes)]
    public async Task<ActionResult<IdDto>> CreateSlide(
        [FromForm] CreateSlideCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        if (!result.IsSuccess)
            return BadRequest(result);
        return Ok(result);
    }

    [HttpPut]
    [RequestSizeLimit(MaxLandingRequestBytes)]
    public async Task<ActionResult<IdDto>> UpdateSlide(
        [FromForm] UpdateSlideCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        if (!result.IsSuccess)
            return BadRequest(result);
        return Ok(result);
    }

    [HttpPut("set-default")]
    public async Task<ActionResult<IdDto>> SetHeroBanner(
        [FromBody] SetHeroBannerCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        return Ok(result);
    }

    [HttpPut("active")]
    public async Task<ActionResult<IdDto>> ActiveSlide(
        [FromBody] ActiveSlideCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        return Ok(result);
    }

    [HttpDelete("{id}")]
    public async Task<ActionResult<IdDto>> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DeleteSlideCommand { Id = id }, cancellationToken);
        if (result.IsUnauthorized)
            return Unauthorized(result);
        return Ok(result);
    }
}