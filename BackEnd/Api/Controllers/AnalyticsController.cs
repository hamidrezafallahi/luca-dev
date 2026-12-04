using Application.Analytics;
using Common;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Controllers;

[Route("api/Analytics")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AnalyticsController(ISender sender) : BaseController
{
    public const string IngestionLimit = "analytics-ingestion";

    [HttpGet("config")]
    [AllowAnonymous]
    public async Task<ActionResult<ServiceResult<AnalyticsPublicConfig>>> GetConfig(CancellationToken cancellationToken) =>
        Ok(await sender.Send(new GetAnalyticsConfigQuery(), cancellationToken));

    [HttpPost("events")]
    [AllowAnonymous]
    [EnableRateLimiting(IngestionLimit)]
    [Consumes("application/json")]
    [RequestSizeLimit(32 * 1024)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ServiceResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> PostEvents([FromBody] AnalyticsBatch batch, CancellationToken cancellationToken)
    {
        var fetchSite = Request.Headers["Sec-Fetch-Site"].ToString();
        if (fetchSite.Length != 0 && fetchSite is not ("same-origin" or "none"))
            return Forbid();

        if (Request.Headers["Sec-GPC"] == "1" || Request.Headers["DNT"] == "1")
            return NoContent();

        var result = await sender.Send(new AnalyticsIngestCommand(batch, Request.Headers.UserAgent.ToString(),
            Request.Host.Host, HttpContext.Connection.RemoteIpAddress), cancellationToken);
        return result.IsSuccess ? NoContent() : BadRequest(result);
    }

    [HttpGet("settings")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<ActionResult<ServiceResult<AnalyticsSettingsDto>>> GetSettings(CancellationToken cancellationToken) =>
        Ok(await sender.Send(new GetAnalyticsSettingsQuery(), cancellationToken));

    [HttpPut("settings")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<ActionResult<ServiceResult<AnalyticsSettingsDto>>> PutSettings(
        [FromBody] AnalyticsSettingsDto settings, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new UpdateAnalyticsSettingsCommand(settings), cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }
}
