using Application.Analytics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Analytics;

public sealed class AnalyticsConversions(
    IServiceScopeFactory scopeFactory, ILogger<AnalyticsConversions> logger) : IAnalyticsConversions
{
    public Task CapturePaymentAsync(int paymentId, string? visitToken, CancellationToken cancellationToken) =>
        RecordAsync("purchase", paymentId, visitToken, cancellationToken);

    public Task RecordLeadAsync(int requestId, string? visitToken, CancellationToken cancellationToken) =>
        RecordAsync("lead_submit", requestId, visitToken, cancellationToken);

    public Task ConfirmPaymentAsync(int paymentId, CancellationToken cancellationToken) =>
        ExecuteAsync("purchase", async (db, token) =>
        {
            if (!await db.AnalyticsSettings.AnyAsync(settings => settings.Enabled, token))
                return;

            var now = DateTime.UtcNow;
            await db.Set<AnalyticsConversion>()
                .Where(conversion => conversion.Kind == "purchase" && conversion.BusinessId == paymentId &&
                    conversion.ConfirmedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(conversion => conversion.ConfirmedAtUtc, now), token);
        }, cancellationToken);

    private Task RecordAsync(string kind, int businessId, string? visitToken, CancellationToken cancellationToken)
    {
        if (visitToken is null || visitToken.Length != 73 ||
            !Guid.TryParseExact(visitToken.AsSpan(0, 36), "D", out var visitorId) ||
            visitToken[36] != ':' ||
            !Guid.TryParseExact(visitToken.AsSpan(37), "D", out var visitId))
            return Task.CompletedTask;

        return ExecuteAsync(kind, async (db, token) =>
        {
            var timeout = await db.AnalyticsSettings.Where(settings => settings.Enabled && settings.TrackPageViews)
                .Select(settings => (int?)settings.SessionTimeoutMinutes).SingleOrDefaultAsync(token);
            if (!timeout.HasValue)
                return;

            var now = DateTime.UtcNow;
            var cutoff = now.AddMinutes(-timeout.Value);
            var visit = await db.AnalyticsVisits.AsNoTracking().Include(visit => visit.Session)
                .SingleOrDefaultAsync(visit => visit.Id == visitId &&
                    visit.Session.VisitorId == visitorId && visit.Session.LastActivityAtUtc >= cutoff, token);
            if (visit is null)
                return;

            // The existing composite PK is the final concurrency guard. Replays
            // should not normally attempt a duplicate insert or replace attribution.
            if (!await db.Set<AnalyticsConversion>().AnyAsync(c => c.Kind == kind && c.BusinessId == businessId, token))
            {
                db.Add(new AnalyticsConversion(kind, businessId, visit, now));
                await db.SaveChangesAsync(token);
            }
            // Repair the capture/settlement race for bound live payments. A delayed
            // capture may arrive after confirmation; never confirm a test payment.
            if (kind == "purchase" && await db.Set<Payment>().AnyAsync(p => p.Id == businessId &&
                p.ProviderCode != null && p.ProviderEnvironment == "live" &&
                p.Status == global::Domain.Enums.Domain.Enums.PaymentStatus.Success && !p.IsDeleted, token))
                await db.Set<AnalyticsConversion>().Where(c => c.Kind == kind && c.BusinessId == businessId &&
                    c.ConfirmedAtUtc == null).ExecuteUpdateAsync(s => s.SetProperty(c => c.ConfirmedAtUtc, now), token);
        }, cancellationToken);
    }

    private async Task ExecuteAsync(string kind, Func<AppDbContext, CancellationToken, Task> write,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            // A separate context keeps optional measurement failures outside commerce transactions.
            await using var scope = scopeFactory.CreateAsyncScope();
            await write(scope.ServiceProvider.GetRequiredService<AppDbContext>(), deadline.Token);
        }
        catch (Exception error)
        {
            logger.LogWarning("Analytics conversion write failed for {ConversionKind} ({ErrorType}).",
                kind, error.GetType().Name);
        }
    }
}
