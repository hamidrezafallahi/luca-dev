using OnlineShop.Domain.Entities;

namespace OnlineShop.Domain.Interfaces;

public sealed record AnalyticsVisitSnapshot(
    Guid VisitId, string Path, string Locale, string? Title, string? ReferrerHost,
    string? Source, string? Medium, string? Campaign, string? Term, string? Content,
    string Channel, long EngagementMs, bool IsExit);

public interface IAnalyticsRepository
{
    Task<AnalyticsSettings> GetSettingsAsync(CancellationToken cancellationToken);
    Task<AnalyticsSettings> UpdateSettingsAsync(Action<AnalyticsSettings> configure, CancellationToken cancellationToken);
    Task StoreAsync(Guid visitorId, IReadOnlyList<AnalyticsVisitSnapshot> visits, int sessionTimeoutMinutes,
        CancellationToken cancellationToken);
}
