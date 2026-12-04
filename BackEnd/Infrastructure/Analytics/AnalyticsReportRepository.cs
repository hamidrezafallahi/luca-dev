using Application.Analytics;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Infrastructure.Persistence;
using System.Data;

namespace OnlineShop.Infrastructure.Analytics;

public sealed class AnalyticsReportRepository(AppDbContext db) : IAnalyticsReportRepository
{
    private static readonly AnalyticsReportMetrics Empty = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public async Task<AnalyticsReportResponse> GetReportAsync(AnalyticsReportFilter filter,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        var settings = await db.AnalyticsSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var zoneId = settings?.ReportingTimeZone ?? "Asia/Tehran";
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zoneId, out var ianaZoneId))
            zoneId = ianaZoneId;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var days = settings?.DefaultRangeDays ?? 30;
        var inactiveBefore = new DateTimeOffset(DateTime.UtcNow.AddMinutes(-(settings?.SessionTimeoutMinutes ?? 30)));
        var tomorrow = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone)).AddDays(1);
        var end = filter.To ?? filter.From?.AddDays(days) ?? tomorrow;
        var start = filter.From ?? end.AddDays(-days);
        var previous = start.AddDays(start.DayNumber - end.DayNumber);
        var currentTotals = await AggregateAsync(filter, start, end, zone, inactiveBefore, "total", cancellationToken);
        var previousTotals = await AggregateAsync(filter, previous, start, zone, inactiveBefore, "total", cancellationToken);
        var series = await AggregateAsync(filter, start, end, zone, inactiveBefore, "daily", cancellationToken);
        var groups = await AggregateAsync(filter, start, end, zone, inactiveBefore, filter.GroupBy, cancellationToken);
        var count = groups.FirstOrDefault()?.TotalRows ?? 0;
        if (groups.Count == 0 && filter.Page > 1)
            count = (await AggregateAsync(filter with { Page = 1, Size = 1 },
                start, end, zone, inactiveBefore, filter.GroupBy, cancellationToken)).FirstOrDefault()?.TotalRows ?? 0;
        var byDate = series.ToDictionary(row => row.Key, row => row.Metrics());
        var daily = Enumerable.Range(0, end.DayNumber - start.DayNumber).Select(offset =>
        {
            var date = start.AddDays(offset);
            return new AnalyticsReportDay(date, byDate.GetValueOrDefault(date.ToString("yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture), Empty));
        }).ToArray();

        await transaction.CommitAsync(cancellationToken);
        return new AnalyticsReportResponse(start, end, zone.Id,
            currentTotals.FirstOrDefault()?.Metrics() ?? Empty,
            previousTotals.FirstOrDefault()?.Metrics() ?? Empty, daily,
            groups.Select(row => new AnalyticsReportRow(row.Key, row.Metrics())
            {
                Title = row.Title,
                Path = row.Path,
                Locale = row.Locale,
                PageType = row.PageType,
                Source = row.Source,
                Medium = row.Medium,
                LandingPath = row.LandingPath,
                Campaign = row.Campaign
            }).ToArray(), count);
    }

    private Task<List<AggregateRow>> AggregateAsync(AnalyticsReportFilter filter, DateOnly start,
        DateOnly end, TimeZoneInfo zone, DateTimeOffset inactiveBefore, string group, CancellationToken cancellationToken)
    {
        var limit = group == "daily" ? 366 : group == "total" ? 1 : filter.Size;
        var offset = group is "daily" or "total" ? 0 : (filter.Page - 1) * filter.Size;
        return db.Database.SqlQuery<AggregateRow>($"""
            WITH parameters AS (
                SELECT ({start}::date::timestamp AT TIME ZONE {zone.Id}::text) AS start_at,
                       ({end}::date::timestamp AT TIME ZONE {zone.Id}::text) AS end_at,
                       {zone.Id}::text AS zone, {group}::text AS mode, {filter.Sort}::text AS sort,
                       {inactiveBefore}::timestamptz AS inactive_before,
                       {filter.Path}::text AS path, {filter.Locale}::text AS locale,
                       {filter.Source}::text AS source, {filter.Campaign}::text AS campaign,
                       {filter.PageType}::text AS page_type
            ), events AS (
                SELECT v."Id", v."SessionId", s."VisitorId", v."Path", v."Locale", v."Title",
                       s."FirstChannel" AS "Channel", s."FirstSource" AS "Source",
                       s."FirstMedium" AS "Medium", s."FirstCampaign" AS "Campaign", v."EngagementMs",
                       v."EnteredAtUtc" AS event_time, NULL::text AS kind, true AS is_view,
                       v."SessionPosition" = 1 AS landing,
                       v."SessionPosition" = s."VisitCount" AND
                           (v."ExitedAtUtc" IS NOT NULL OR s."LastActivityAtUtc" < p.inactive_before) AS exit_page,
                       NULL::text AS landing_path
                FROM "AnalyticsVisits" v JOIN "AnalyticsSessions" s ON s."Id" = v."SessionId"
                CROSS JOIN parameters p
                WHERE v."EnteredAtUtc" >= p.start_at AND v."EnteredAtUtc" < p.end_at AND p.mode <> 'conversion'
                UNION ALL
                SELECT NULL, c."SessionId", NULL, c."Path", c."Locale", NULL,
                       COALESCE(c."Channel", 'direct'), c."Source", c."Medium", c."Campaign",
                       0, c."ConfirmedAtUtc", c."Kind", false, false, false, landing_visit."Path"
                FROM "AnalyticsConversions" c CROSS JOIN parameters p
                LEFT JOIN "AnalyticsVisits" landing_visit
                    ON p.mode = 'conversion' AND landing_visit."SessionId" = c."SessionId"
                        AND landing_visit."SessionPosition" = 1
                WHERE c."ConfirmedAtUtc" >= p.start_at AND c."ConfirmedAtUtc" < p.end_at
            ), labeled AS (
                SELECT e.*, CASE
                    WHEN split_part(e."Path", '/', 3) = '' THEN 'home'
                    WHEN split_part(e."Path", '/', 3) IN ('products','blog','story')
                        THEN split_part(e."Path", '/', 3)
                    ELSE 'other' END AS page_type
                FROM events e
            ), segment AS (
                SELECT e.*, CASE p.mode
                    WHEN 'daily' THEN to_char(e.event_time AT TIME ZONE p.zone, 'YYYY-MM-DD')
                    WHEN 'page' THEN COALESCE(e."Path", '')
                    WHEN 'source' THEN e."Channel"
                    WHEN 'campaign' THEN jsonb_build_array(e."Campaign", e."Source", e."Medium")::text
                    WHEN 'conversion' THEN jsonb_build_array(e.kind, e."Path", e."Campaign",
                        e."Source", e."Medium", e.landing_path)::text
                    ELSE '' END AS key, p.mode
                FROM labeled e CROSS JOIN parameters p
                WHERE (p.path IS NULL OR p.path = e."Path")
                  AND (p.locale IS NULL OR p.locale = e."Locale")
                  AND (p.source IS NULL OR p.source = e."Channel")
                  AND (p.campaign IS NULL OR p.campaign = e."Campaign")
                  AND (p.page_type IS NULL OR p.page_type = e.page_type)
            ), session_aggregate AS (
                SELECT key, "SessionId",
                    count(*) FILTER (WHERE is_view) AS views,
                    sum("EngagementMs") AS engaged_ms,
                    bool_or(NOT is_view) AS converted
                FROM segment WHERE "SessionId" IS NOT NULL GROUP BY key, "SessionId"
            ), session_totals AS (
                SELECT key, count(*) FILTER (WHERE views > 0) AS sessions,
                    count(*) FILTER (WHERE views > 0 AND (views >= 2 OR engaged_ms >= 10000 OR converted)) AS engaged,
                    count(*) FILTER (WHERE views > 0 AND converted) AS converted
                FROM session_aggregate GROUP BY key
            ), event_totals AS (
                SELECT key, max(mode) AS mode,
                    max("Title") AS title, max("Path") AS path, max("Locale") AS locale,
                    max(page_type) AS page_type, max("Source") AS source, max("Medium") AS medium,
                    max("Campaign") AS campaign, max(kind) AS kind, max(landing_path) AS landing_path,
                    count(*) FILTER (WHERE is_view) AS views,
                    count(DISTINCT "VisitorId") AS visitors,
                    count(DISTINCT ("SessionId", "Path")) FILTER (WHERE is_view) AS unique_views,
                    count(*) FILTER (WHERE NOT is_view) AS conversions,
                    count(*) FILTER (WHERE landing) AS landings,
                    count(*) FILTER (WHERE exit_page) AS exits,
                    sum("EngagementMs") AS engagement
                FROM segment GROUP BY key
            ), results AS (
                SELECT e.key AS "Key",
                    CASE WHEN e.mode = 'page' THEN e.title WHEN e.mode = 'campaign' THEN e.campaign
                         WHEN e.mode = 'conversion' THEN e.kind END AS "Title",
                    CASE WHEN e.mode IN ('page', 'conversion') THEN e.path END AS "Path",
                    CASE WHEN e.mode = 'page' THEN e.locale END AS "Locale",
                    CASE WHEN e.mode = 'page' THEN e.page_type END AS "PageType",
                    CASE WHEN e.mode IN ('campaign', 'conversion') THEN e.source END AS "Source",
                    CASE WHEN e.mode IN ('campaign', 'conversion') THEN e.medium END AS "Medium",
                    CASE WHEN e.mode IN ('campaign', 'conversion') THEN e.campaign END AS "Campaign",
                    CASE WHEN e.mode = 'conversion' THEN e.landing_path END AS "LandingPath",
                    e.views AS "Views", COALESCE(s.sessions, 0) AS "Sessions", e.visitors AS "Visitors",
                    e.unique_views AS "UniqueViews", e.conversions AS "Conversions",
                    e.landings AS "Landings", e.exits AS "Exits",
                    COALESCE(s.engaged, 0) AS "EngagedSessions",
                    COALESCE(s.converted, 0) AS "ConvertedSessions",
                    COALESCE(e.engagement, 0)::numeric AS "EngagementMs",
                    count(*) OVER () AS "TotalRows"
                FROM event_totals e LEFT JOIN session_totals s USING (key)
            )
            SELECT results.* FROM results CROSS JOIN parameters p
            ORDER BY CASE WHEN p.mode <> 'daily' THEN CASE p.sort
                WHEN 'sessions' THEN "Sessions" WHEN 'visitors' THEN "Visitors"
                WHEN 'engagement' THEN COALESCE("EngagementMs" / NULLIF("Views", 0), 0)
                WHEN 'conversions' THEN "Conversions" ELSE "Views" END END DESC,
                "Key"
            LIMIT {limit} OFFSET {offset}
            """).ToListAsync(cancellationToken);
    }

    private sealed class AggregateRow
    {
        public string Key { get; set; } = null!;
        public string? Title { get; set; }
        public string? Path { get; set; }
        public string? Locale { get; set; }
        public string? PageType { get; set; }
        public string? Source { get; set; }
        public string? Medium { get; set; }
        public string? Campaign { get; set; }
        public string? LandingPath { get; set; }
        public long Views { get; set; }
        public long Sessions { get; set; }
        public long Visitors { get; set; }
        public long UniqueViews { get; set; }
        public long Conversions { get; set; }
        public long Landings { get; set; }
        public long Exits { get; set; }
        public long EngagedSessions { get; set; }
        public long ConvertedSessions { get; set; }
        public decimal EngagementMs { get; set; }
        public long TotalRows { get; set; }

        public AnalyticsReportMetrics Metrics() => new(Views, Sessions, Visitors, UniqueViews,
            Views == 0 ? 0 : EngagementMs / Views, Sessions == 0 ? 0 : EngagementMs / Sessions,
            EngagedSessions, Conversions, Sessions == 0 ? 0 : (decimal)ConvertedSessions / Sessions,
            Landings, Exits);
    }
}
