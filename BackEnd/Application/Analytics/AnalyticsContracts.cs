using Common;
using MediatR;
using System.Net;
using System.Text.Json.Serialization;

namespace Application.Analytics;

/// <summary>A cumulative snapshot from one analytics page visit.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AnalyticsVisitInput(
    Guid VisitId, string Path, string Locale, string? Title, string? ReferrerHost,
    string? Source, string? Medium, string? Campaign, string? Term, string? Content,
    long EngagementMs, string Kind);

/// <summary>A bounded batch of cumulative visit snapshots associated with an anonymous browser.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AnalyticsBatch(Guid VisitorId, bool ConsentGranted, AnalyticsVisitInput?[] Events);

/// <summary>Policy fields the storefront needs before collecting analytics.</summary>
public sealed record AnalyticsPublicConfig(
    bool Enabled, bool TrackPageViews, bool TrackEngagement, bool RequireConsent, string[] ExcludedPaths,
    string[] AllowedUtmParameters);

/// <summary>The complete administrator policy for tracking and reporting.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AnalyticsSettingsDto(
    bool Enabled, bool TrackPageViews, bool TrackEngagement, bool RequireConsent,
    bool FilterBots, int SessionTimeoutMinutes, int RetentionDays, int DefaultRangeDays,
    string ReportingTimeZone, string[] ExcludedPaths, string[]? AllowedUtmParameters = null,
    string[]? ExcludedReferrers = null, string[]? ExcludedNetworks = null);

public sealed record AnalyticsIngestCommand(AnalyticsBatch Batch, string UserAgent, string RequestHost,
    IPAddress? RemoteIpAddress = null)
    : IRequest<ServiceResponse>;

public sealed record GetAnalyticsConfigQuery : IRequest<ServiceResult<AnalyticsPublicConfig>>;

public sealed record GetAnalyticsSettingsQuery : IRequest<ServiceResult<AnalyticsSettingsDto>>;

public sealed record UpdateAnalyticsSettingsCommand(AnalyticsSettingsDto Settings)
    : IRequest<ServiceResult<AnalyticsSettingsDto>>;
