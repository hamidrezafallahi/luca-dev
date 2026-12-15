using Application.Common.Interfaces;
using Infrastructure.Services.payment;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApi.Controllers;

[ApiController]
[Route("api/payments/webhooks")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PaymentWebhooksController(PaymentProviderResolver providers, PaymentWebhookInbox inbox) : ControllerBase
{
    [HttpPost("kartik")]
    [AllowAnonymous]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Kartik(CancellationToken ct)
    {
        const int maxBody = 1024 * 1024;
        if (Request.ContentLength > maxBody) return StatusCode(413);
        if (!Request.Headers.TryGetValue("Kartik-Signature", out var signature) ||
            signature.Count != 1 || string.IsNullOrEmpty(signature[0]) || signature[0]!.Length > 4096 ||
            providers.FindRegistered("Kartik") is not IPaymentWebhookGateway gateway)
            return Unauthorized();
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await Request.Body.ReadAsync(chunk.AsMemory(), ct)) > 0)
        {
            if (buffer.Length + read > maxBody) return StatusCode(413);
            buffer.Write(chunk, 0, read);
        }
        var notice = gateway.AuthenticateWebhook(buffer.ToArray(),
            new Dictionary<string, string> { ["Kartik-Signature"] = signature[0]! }, DateTimeOffset.UtcNow);
        if (notice == null) return Unauthorized();
        // Acknowledge only after durable insertion, never call provider or settle on this request.
        return await inbox.AcceptAsync("Kartik", notice, ct) ? Ok() : Conflict();
    }
}
