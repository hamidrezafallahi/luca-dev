using Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;

namespace Infrastructure.Services.payment;

public sealed class PaymentWebhookInbox(AppDbContext db)
{
    public async Task<bool> AcceptAsync(string provider, ProviderPaymentNotice notice, CancellationToken ct)
    {
        if (provider != "Kartik" || string.IsNullOrEmpty(notice.MerchantIdentity) ||
            string.IsNullOrEmpty(notice.EventId) || notice.EventId.Length > 200 ||
            notice.MerchantIdentity.Length > 200 || notice.EventType.Length > 32 ||
            (notice.EventType == "ping" ? notice.ProviderPaymentId != null || notice.ExternalOrderId != null :
                notice.EventType is not ("payment.paid" or "payment.expired" or "payment.canceled") ||
                string.IsNullOrEmpty(notice.ProviderPaymentId) || string.IsNullOrEmpty(notice.ExternalOrderId) ||
                notice.ProviderPaymentId.Length > 200 || notice.ExternalOrderId.Length > 100)) return false;
        var mode = notice.IsTest ? "test" : "live";
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? processed = notice.EventType == "ping" || notice.IsTest ? now : null;
        // Atomic insert; repeated delivery cannot replace immutable identity or reset processing.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "PaymentWebhookEvents" ("ProviderCode", "MerchantIdentity", "Environment", "EventId",
                "EventType", "ProviderPaymentId", "ExternalOrderId", "ReceivedAt", "NextAttemptAt", "ProcessedAt")
            VALUES ({provider}, {notice.MerchantIdentity}, {mode}, {notice.EventId},
                {notice.EventType}, {notice.ProviderPaymentId}, {notice.ExternalOrderId}, {now}, {now}, {processed})
            ON CONFLICT ("ProviderCode", "MerchantIdentity", "Environment", "EventId") DO NOTHING
            """, ct);
        var saved = await db.Set<PaymentWebhookEvent>().AsNoTracking().SingleAsync(e =>
            e.ProviderCode == provider && e.MerchantIdentity == notice.MerchantIdentity &&
            e.Environment == mode && e.EventId == notice.EventId, ct);
        return saved.EventType == notice.EventType && saved.ProviderPaymentId == notice.ProviderPaymentId &&
            saved.ExternalOrderId == notice.ExternalOrderId;
    }
}
