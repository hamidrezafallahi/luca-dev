using global::Application.Capabilities.Customer;
using global::Application.Common;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using OnlineShop.Domain.Interfaces;
using System.Security.Cryptography;
using System.Text.Json;

namespace Api.Security;

// Protected payload is not an authorization credential. A current human customer
// session, exact owner, current quote and explicit POST are still required.
public sealed record CheckoutTicket(int CustomerId, CheckoutSelection Selection, string Fingerprint, DateTimeOffset ExpiresAt);
public static class CustomerCheckoutHandoff
{
    private const string Purpose = "Luca.CustomerCheckoutHandoff.v1";
    public static string Protect(IDataProtectionProvider provider, CheckoutTicket ticket) =>
        provider.CreateProtector(Purpose).Protect(JsonSerializer.Serialize(ticket));

    public static CheckoutTicket? Read(IDataProtectionProvider provider, string? value, int owner)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 4096 ||
            !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        try
        {
            var ticket = JsonSerializer.Deserialize<CheckoutTicket>(provider.CreateProtector(Purpose).Unprotect(value));
            return ticket != null && ticket.CustomerId == owner && ticket.ExpiresAt > DateTimeOffset.UtcNow &&
                ticket.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(5) &&
                ShoppingCartHandler.ValidRevision(ticket.Fingerprint) && ticket.Selection != null ? ticket : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException) { return null; }
    }

    public static async Task<IResult> Preview(HttpContext ctx, IUserRepository users, ISender sender, IDataProtectionProvider protector)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (!CustomerOAuth.CorrectOrigin(ctx, ctx.RequestServices.GetRequiredService<IConfiguration>())) return Results.NotFound();
        var actor = await CustomerAccess.ActiveActorAsync(ctx, users);
        if (actor is not { RoleId: 6 }) return Results.Forbid();
        var values = ctx.Request.Query["ticket"];
        var ticket = values.Count == 1 ? Read(protector, values[0], actor.Id) : null;
        if (ticket == null) return Results.Conflict();
        var review = await sender.Send(new ReviewMyCheckout(actor.Id, ticket.Selection), ctx.RequestAborted);
        if (!review.Ok || review.Data == null || review.Data.Fingerprint != ticket.Fingerprint) return Results.Conflict();
        return Results.Ok(review.Data);
    }

    public static async Task<IResult> Confirm(HttpContext ctx, IUserRepository users, ISender sender, IDataProtectionProvider protector)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (!CustomerOAuth.CorrectOrigin(ctx, ctx.RequestServices.GetRequiredService<IConfiguration>())) return Results.NotFound();
        var actor = await CustomerAccess.ActiveActorAsync(ctx, users);
        if (actor is not { RoleId: 6 }) return Results.Forbid();
        if (!ctx.Request.HasFormContentType || ctx.Request.ContentLength is > 8192) return Results.BadRequest();
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        var ticket = form.Count == 1 && form["ticket"].Count == 1 ? Read(protector, form["ticket"][0], actor.Id) : null;
        if (ticket == null) return Results.Conflict();
        var s = ticket.Selection;
        var result = await sender.Send(new global::CheckoutCartCommand
        {
            ShippingAddressId = s.AddressId, ShippingMethodId = s.ShippingMethodId, PaymentMethodId = s.PaymentMethodId,
            DiscountCode = s.DiscountCode, ApprovedCustomerId = actor.Id, ApprovedFingerprint = ticket.Fingerprint
        }, ctx.RequestAborted);
        return result.IsSuccess && result.Data != null && result.Data.OrderId > 0
            ? Results.Ok(new { orderId = result.Data.OrderId }) : Results.Conflict();
    }
}
