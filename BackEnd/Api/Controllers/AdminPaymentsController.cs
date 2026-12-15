using Api.Controllers;
using Application.Common;
using Application.Common.Interfaces;
using OnlineShop.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Application.Dtos;
using Application.Queries;
using Common;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.Controllers
{
    [ApiController]
    [Route("api/admin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AdminPaymentsController : BaseController
    {
        private readonly IMediator _mediator;

        public AdminPaymentsController(IMediator mediator)
        {
            _mediator = mediator;
        }

        // Only sanitized configuration metadata is returned, never ConfigJson,
        // API keys, webhook secrets or hosted payment URLs.
        [HttpGet("payment-providers")]
        [Authorize(Roles = "SuperAdmin,Admin")]
        public async Task<IActionResult> Providers([FromServices] PaymentProviderResolver providers,
            [FromServices] IPaymentMethodRepository methods, [FromServices] IUserRepository users, CancellationToken ct)
        {
            var actor = await CustomerAccess.ActiveActorAsync(HttpContext, users);
            if (actor == null) return Unauthorized();
            if (!CustomerAccess.IsAccountAdmin(actor)) return StatusCode(403);
            var rows = await methods.Query().AsNoTracking().OrderBy(m => m.DisplayOrder).ThenBy(m => m.Id).ToListAsync(ct);
            return Ok(new { isSuccess = true, data = providers.RegisteredProviders().Select(provider =>
            {
                var release = provider as IPaymentStorefrontRelease;
                return new
                {
                    provider.Code, Configured = provider.CanStart, Environment = release?.Environment ?? "legacy",
                    ReleaseApproved = release?.ReleaseApproved ?? true,
                    SupportsHealth = provider is IPaymentProviderHealthGateway,
                    Methods = rows.Where(m => m.Code == provider.Code).Select(m => new
                    {
                        m.Id, m.Title, m.DisplayOrder, m.IsActive, m.IsOnline,
                        Available = m.IsActive && m.IsOnline && providers.ResolveForNewPayment(m.Code) != null
                    })
                };
            }) });
        }

        [HttpPost("payment-providers/{code}/health")]
        [Authorize(Roles = "SuperAdmin,Admin")]
        public async Task<IActionResult> Health(string code, [FromServices] PaymentProviderResolver providers,
            [FromServices] IUserRepository users, CancellationToken ct)
        {
            var actor = await CustomerAccess.ActiveActorAsync(HttpContext, users);
            if (actor == null) return Unauthorized();
            if (!CustomerAccess.IsAccountAdmin(actor)) return StatusCode(403);
            if (providers.FindRegistered(code) is not IPaymentProviderHealthGateway gateway)
                return Ok(new { isSuccess = false, error = "بررسی اتصال برای این ارائه‌دهنده پشتیبانی نمی‌شود." });
            try
            {
                var health = await gateway.CheckConnectionAsync(ct);
                return Ok(new { isSuccess = true, data = new { health.Environment, health.CanCreatePayments } });
            }
            catch (Exception ex) when (ex is PaymentProviderException or HttpRequestException or OperationCanceledException)
            {
                return Ok(new { isSuccess = false, error = "اتصال یا هویت پذیرنده تأیید نشد." });
            }
        }

        [HttpGet("payments")]
        [Authorize(Roles = "SuperAdmin,Admin")]
        public async Task<ActionResult<ServiceResult<ListDto<PaymentDto>>>> GetPayments([FromQuery] GetAllPaymentsQuery query)
        {
            var result = await _mediator.Send(query);
            if (result.IsUnauthorized)
                return Unauthorized(result);
            if (result.IsForbidden) return StatusCode(403, result);

            return Ok(result);
        }
    }
}
