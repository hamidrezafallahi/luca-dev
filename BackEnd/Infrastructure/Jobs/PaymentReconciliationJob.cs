using Application.Analytics;
using Application.Common.Interfaces;
using Application.Handler.CommandHandler;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;
using PaymentStatus = Domain.Enums.Domain.Enums.PaymentStatus;

namespace OnlineShop.Infrastructure.Jobs;

internal sealed class PaymentReconciliationInitializer(IRecurringJobManager jobs) : IDataInitializer
{
    public void InitializeData() => jobs.AddOrUpdate<PaymentReconciliationJob>("payment-reconciliation",
        job => job.RunAsync(CancellationToken.None), Cron.Minutely());
}

public sealed class PaymentReconciliationJob(IServiceScopeFactory scopes, ILogger<PaymentReconciliationJob> logger)
{
    // Bounded work per invocation; isolate each attempt in a new scope/transaction.
    // The order-row lock is the correctness boundary, not the Hangfire distributed lock.
    private const int BatchSize = 10;

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task RunAsync(CancellationToken ct)
    {
        await using var scanScope = scopes.CreateAsyncScope();
        var db = scanScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var notices = await db.Set<PaymentWebhookEvent>().AsNoTracking()
            .Where(e => e.ProcessedAt == null && e.NextAttemptAt <= now)
            .OrderBy(e => e.NextAttemptAt).ThenBy(e => e.EventId).Take(BatchSize).ToListAsync(ct);
        foreach (var notice in notices)
        {
            ct.ThrowIfCancellationRequested();
            bool done = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var repo = scope.ServiceProvider.GetRequiredService<OnlineShop.Domain.Interfaces.IPaymentRepository>();
                var candidate = await repo.FindBoundByExternalOrderAsync(notice.ProviderCode, notice.MerchantIdentity,
                    notice.Environment, notice.ExternalOrderId!, ct);
                if (candidate != null)
                {
                    var paidNotice = notice.EventType == "payment.paid" ||
                        await db.Set<PaymentWebhookEvent>().AnyAsync(e => e.ProcessedAt == null &&
                            e.ProviderCode == candidate.ProviderCode && e.MerchantIdentity == candidate.MerchantIdentity &&
                            e.Environment == candidate.ProviderEnvironment && e.ExternalOrderId == candidate.ExternalOrderId &&
                            e.EventType == "payment.paid", ct);
                    done = await ReconcileAsync(scope.ServiceProvider, candidate, notice.ProviderPaymentId, ct, paidNotice);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Payment webhook reconciliation failed ({ErrorType}).", ex.GetType().Name);
            }
            var eventRow = db.Set<PaymentWebhookEvent>().Where(e => e.ProviderCode == notice.ProviderCode &&
                e.MerchantIdentity == notice.MerchantIdentity && e.Environment == notice.Environment &&
                e.EventId == notice.EventId && e.ProcessedAt == null);
            if (done)
                await eventRow.ExecuteUpdateAsync(s => s.SetProperty(e => e.ProcessedAt, DateTimeOffset.UtcNow), ct);
            else
                await eventRow.ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddMinutes(5)), ct);
        }

        // Lost webhooks and process crashes: fair polling, no second Create. Continue
        // checking released orders for seven days; later notices still enter the inbox.
        var cutoff = now.AddMinutes(-5);
        var dispatchGrace = DateTime.UtcNow.AddMinutes(-2);
        var releasedCutoff = now.AddDays(-7);
        var candidates = await db.Set<Payment>().AsNoTracking()
            .Where(p => p.ProviderCode != null && p.ProviderEnvironment == "live" && !p.IsDeleted && p.IsActive &&
                (p.Status == PaymentStatus.Unknown ||
                 (p.Status == PaymentStatus.Cancelled && p.ReconciliationState == Payment.ReservationReleased &&
                  p.ProviderExpiresAt >= releasedCutoff)) &&
                p.CreatedAt <= dispatchGrace &&
                (p.LastReconciledAt == null || p.LastReconciledAt <= cutoff))
            .OrderBy(p => p.LastReconciledAt.HasValue).ThenBy(p => p.LastReconciledAt).ThenBy(p => p.Id)
            .Take(BatchSize).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var paidNotice = await db.Set<PaymentWebhookEvent>().AnyAsync(e => e.ProcessedAt == null &&
                    e.ProviderCode == candidate.ProviderCode && e.MerchantIdentity == candidate.MerchantIdentity &&
                    e.Environment == candidate.ProviderEnvironment && e.ExternalOrderId == candidate.ExternalOrderId &&
                    e.EventType == "payment.paid", ct);
                await ReconcileAsync(scope.ServiceProvider, candidate, null, ct, paidNotice);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Scheduled payment reconciliation failed ({ErrorType}).", ex.GetType().Name);
            }
            await db.Set<Payment>().Where(p => p.Id == candidate.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReconciledAt, DateTimeOffset.UtcNow), ct);
        }

        // Retry existing attribution only; never manufacture a visit or conversion.
        if (await db.AnalyticsSettings.AnyAsync(s => s.Enabled, ct))
        {
            var conversionIds = await (from conversion in db.Set<AnalyticsConversion>()
                join p in db.Set<Payment>() on conversion.BusinessId equals p.Id
                where conversion.Kind == "purchase" && conversion.ConfirmedAtUtc == null &&
                    p.ProviderCode != null && p.ProviderEnvironment == "live" &&
                    p.Status == PaymentStatus.Success && p.ReconciliationState == Payment.Settled && !p.IsDeleted
                orderby conversion.CreatedAtUtc, p.Id
                select p.Id).Take(BatchSize).ToListAsync(ct);
            var analytics = scanScope.ServiceProvider.GetRequiredService<IAnalyticsConversions>();
            foreach (var id in conversionIds) await analytics.ConfirmPaymentAsync(id, ct);
        }
    }

    private static async Task<bool> ReconcileAsync(IServiceProvider services, Payment candidate,
        string? eventPaymentId, CancellationToken ct, bool paidNotice)
    {
        if (services.GetRequiredService<PaymentProviderResolver>().FindRegistered(candidate.ProviderCode)
            is not IBoundPaymentGateway gateway) return false;
        return await services.GetRequiredService<BoundPaymentLifecycle>()
            .ReconcileTrustedAsync(candidate, gateway, eventPaymentId, ct, paidNotice);
    }
}
