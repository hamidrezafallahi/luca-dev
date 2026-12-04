namespace OnlineShop.Domain.Entities;

public sealed class AnalyticsSettings
{
    public const int SingletonId = 1;
    public static IReadOnlyList<string> SupportedUtmParameters { get; } =
        Array.AsReadOnly(new[] { "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content" });
    public int Id { get; private set; } = SingletonId;
    public bool Enabled { get; private set; }
    public bool TrackPageViews { get; private set; } = true;
    public bool TrackEngagement { get; private set; } = true;
    public bool RequireConsent { get; private set; } = true;
    public bool FilterBots { get; private set; } = true;
    public int SessionTimeoutMinutes { get; private set; } = 30;
    public int RetentionDays { get; private set; } = 90;
    public int DefaultRangeDays { get; private set; } = 30;
    public string ReportingTimeZone { get; private set; } = "Asia/Tehran";
    public string[] ExcludedPaths { get; private set; } = [];
    public string[] AllowedUtmParameters { get; private set; } = [.. SupportedUtmParameters];
    public string[] ExcludedReferrers { get; private set; } = [];
    public string[] ExcludedNetworks { get; private set; } = [];

    public void Configure(bool enabled, bool trackPageViews, bool trackEngagement, bool requireConsent,
        bool filterBots, int sessionTimeoutMinutes, int retentionDays, int defaultRangeDays,
        string reportingTimeZone, string[] excludedPaths, string[]? allowedUtmParameters = null,
        string[]? excludedReferrers = null, string[]? excludedNetworks = null)
    {
        Enabled = enabled;
        TrackPageViews = trackPageViews;
        TrackEngagement = trackEngagement;
        RequireConsent = requireConsent;
        FilterBots = filterBots;
        SessionTimeoutMinutes = sessionTimeoutMinutes;
        RetentionDays = retentionDays;
        DefaultRangeDays = defaultRangeDays;
        ReportingTimeZone = reportingTimeZone;
        ExcludedPaths = excludedPaths;
        AllowedUtmParameters = allowedUtmParameters ?? AllowedUtmParameters;
        ExcludedReferrers = excludedReferrers ?? ExcludedReferrers;
        ExcludedNetworks = excludedNetworks ?? ExcludedNetworks;
    }
}
