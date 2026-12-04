using Common;
using MediatR;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;

namespace Application.Analytics;

public sealed class AnalyticsHandlers(IAnalyticsRepository repository) :
    IRequestHandler<AnalyticsIngestCommand, ServiceResponse>,
    IRequestHandler<GetAnalyticsConfigQuery, ServiceResult<AnalyticsPublicConfig>>,
    IRequestHandler<GetAnalyticsSettingsQuery, ServiceResult<AnalyticsSettingsDto>>,
    IRequestHandler<UpdateAnalyticsSettingsCommand, ServiceResult<AnalyticsSettingsDto>>
{
    public async Task<ServiceResponse> Handle(AnalyticsIngestCommand request, CancellationToken cancellationToken)
    {
        var batch = request.Batch;
        if (batch.VisitorId == Guid.Empty || batch.Events is not { Length: >= 1 and <= 20 })
            return ServiceResponse.Failed("Invalid analytics batch.");

        var settings = await repository.GetSettingsAsync(cancellationToken);
        if (!settings.Enabled || !settings.TrackPageViews ||
            (settings.RequireConsent && !batch.ConsentGranted) ||
            AnalyticsTrackingPolicy.IsInternalAddress(request.RemoteIpAddress, settings.ExcludedNetworks) ||
            (settings.FilterBots && AnalyticsTrackingPolicy.IsAutomation(request.UserAgent)))
            return ServiceResponse.Ok();

        var visits = new List<AnalyticsVisitSnapshot>(batch.Events.Length);
        foreach (var visit in batch.Events)
        {
            if (visit is null || !AnalyticsTrackingPolicy.TryCreateSnapshot(visit, request.RequestHost, settings, out var snapshot))
                return ServiceResponse.Failed("Invalid analytics visit snapshot.");
            if (snapshot is not null)
                visits.Add(snapshot);
        }

        if (visits.Count != 0)
            await repository.StoreAsync(batch.VisitorId, visits, settings.SessionTimeoutMinutes, cancellationToken);

        return ServiceResponse.Ok();
    }

    public async Task<ServiceResult<AnalyticsPublicConfig>> Handle(GetAnalyticsConfigQuery request, CancellationToken cancellationToken)
    {
        var settings = await repository.GetSettingsAsync(cancellationToken);
        return ServiceResult<AnalyticsPublicConfig>.Ok(new(settings.Enabled, settings.TrackPageViews,
            settings.TrackEngagement, settings.RequireConsent, settings.ExcludedPaths, settings.AllowedUtmParameters));
    }

    public async Task<ServiceResult<AnalyticsSettingsDto>> Handle(GetAnalyticsSettingsQuery request, CancellationToken cancellationToken) =>
        ServiceResult<AnalyticsSettingsDto>.Ok(ToDto(await repository.GetSettingsAsync(cancellationToken)));

    public async Task<ServiceResult<AnalyticsSettingsDto>> Handle(UpdateAnalyticsSettingsCommand request, CancellationToken cancellationToken)
    {
        var settings = request.Settings;
        if (settings.SessionTimeoutMinutes is < 5 or > 120 || settings.RetentionDays is < 7 or > 730 ||
            settings.DefaultRangeDays is < 1 or > 90 || settings.DefaultRangeDays > settings.RetentionDays ||
            settings.ExcludedPaths is not { Length: <= 30 } ||
            (settings.AllowedUtmParameters is { } allowed &&
                (allowed.Length > AnalyticsSettings.SupportedUtmParameters.Count ||
                    allowed.Any(parameter => !AnalyticsSettings.SupportedUtmParameters.Contains(parameter)))) ||
            (settings.ExcludedReferrers?.Length > 30) || (settings.ExcludedNetworks?.Length > 30) ||
            string.IsNullOrWhiteSpace(settings.ReportingTimeZone) || settings.ReportingTimeZone.Length > 64 ||
            !TryNormalizeTimeZone(settings.ReportingTimeZone, out var ianaTimeZone))
            return ServiceResult<AnalyticsSettingsDto>.Failed("Invalid analytics settings.");

        var decodedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in settings.ExcludedPaths)
        {
            if (!AnalyticsTrackingPolicy.TryNormalizePath(path, out _, out var decoded))
                return ServiceResult<AnalyticsSettingsDto>.Failed("Invalid excluded analytics path.");
            decodedPaths.Add(decoded);
        }

        var referrers = NormalizeRules(settings.ExcludedReferrers, AnalyticsTrackingPolicy.TryNormalizeReferrerHost);
        var networks = NormalizeRules(settings.ExcludedNetworks, AnalyticsTrackingPolicy.TryNormalizeNetwork);
        if ((settings.ExcludedReferrers is not null && referrers is null) ||
            (settings.ExcludedNetworks is not null && networks is null))
            return ServiceResult<AnalyticsSettingsDto>.Failed("Invalid excluded referrer or network.");

        var persisted = await repository.UpdateSettingsAsync(entity => entity.Configure(
            settings.Enabled, settings.TrackPageViews, settings.TrackEngagement, settings.RequireConsent,
            settings.FilterBots, settings.SessionTimeoutMinutes, settings.RetentionDays, settings.DefaultRangeDays,
            ianaTimeZone, [.. decodedPaths], settings.AllowedUtmParameters?.Distinct().ToArray(), referrers,
            networks), cancellationToken);
        return ServiceResult<AnalyticsSettingsDto>.Ok(ToDto(persisted));
    }

    private static AnalyticsSettingsDto ToDto(AnalyticsSettings settings) =>
        new(settings.Enabled, settings.TrackPageViews, settings.TrackEngagement, settings.RequireConsent,
            settings.FilterBots, settings.SessionTimeoutMinutes, settings.RetentionDays, settings.DefaultRangeDays,
            settings.ReportingTimeZone, settings.ExcludedPaths, settings.AllowedUtmParameters,
            settings.ExcludedReferrers, settings.ExcludedNetworks);

    private delegate bool NormalizeRule(string? value, out string normalized);

    private static string[]? NormalizeRules(string[]? rules, NormalizeRule normalize)
    {
        if (rules is null)
            return null;

        var normalizedRules = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            if (!normalize(rule, out var normalized))
                return null;
            normalizedRules.Add(normalized);
        }
        return [.. normalizedRules];
    }

    private static bool TryNormalizeTimeZone(string id, out string ianaId)
    {
        ianaId = string.Empty;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out _))
            return false;

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var converted))
        {
            ianaId = converted;
            return true;
        }

        // Use the runtime's own IANA spelling to preserve case-sensitive PostgreSQL zone names.
        var match = TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(zone =>
            zone.HasIanaId && string.Equals(zone.Id, id, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            ianaId = match.Id;
            return true;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _))
        {
            ianaId = id;
            return true;
        }

        return false;
    }
}
