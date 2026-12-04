using Application.Analytics;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[Route("api/Analytics")]
[Authorize(Roles = "SuperAdmin,Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AnalyticsReportsController(ISender sender) : BaseController
{
    /// <summary>Returns analytics totals, comparison, daily series and a paginated breakdown.</summary>
    [HttpGet("report")]
    public async Task<IActionResult> GetReport([FromQuery] AnalyticsReportFilter filter,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetAnalyticsReportQuery(filter), cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }
}
