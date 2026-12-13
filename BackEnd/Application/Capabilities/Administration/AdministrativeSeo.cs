using Application.Analytics;
using Application.Capabilities.Content;
using Application.Common.Interfaces;
using Application.Queries;
using MediatR;
using Microsoft.Extensions.Configuration;

namespace Application.Capabilities.Administration;

// Fixed report kinds are internal application requests, never caller-selected dispatch.
public enum AdministrativeSeoKind { Inventory, MetaAudit, Refresh, InternalLinks, Settings, Health, Analytics }

public sealed record GetAdministrativeSeoReport(string ClientId, AdministrativeSeoKind Kind,
    int Take = 20, int StaleDays = 90, int BlogId = 0, int Page = 1,
    DateOnly? From = null, DateOnly? ToExclusive = null) : IRequest<ArticleOutcome>;

public static class AdministrativeSeoAccess
{
    public static bool Allowed(IConfiguration config, string client, AdministrativeSeoKind kind) =>
        ArticleValidation.Identifier(client) &&
        ArticleApprovalAuthority.IsMcpClient(config, client) &&
        config.GetValue<bool>("AgentInterface:ServiceEnabled") &&
        config.GetValue<bool>("ContentIntegration:Enabled") &&
        config.GetValue<bool>($"AgentInterface:AdministrativeSeoClients:{client}") &&
        (kind != AdministrativeSeoKind.Health || config.GetValue<bool>($"AgentInterface:AdministrativeSeoProbeClients:{client}")) &&
        (kind != AdministrativeSeoKind.Analytics || config.GetValue<bool>($"AgentInterface:AdministrativeAnalyticsClients:{client}"));

    public static bool Valid(GetAdministrativeSeoReport q) => q.Kind switch
    {
        AdministrativeSeoKind.Inventory or AdministrativeSeoKind.Refresh =>
            q.Take is >= 1 and <= 20 && q.StaleDays is >= 7 and <= 730,
        AdministrativeSeoKind.MetaAudit => q.Take is >= 1 and <= 30,
        AdministrativeSeoKind.InternalLinks => q.BlogId > 0 && q.Take is >= 1 and <= 20,
        AdministrativeSeoKind.Settings => q.Page is >= 1 and <= 1000 && q.Take is >= 1 and <= 20,
        AdministrativeSeoKind.Health => true,
        AdministrativeSeoKind.Analytics => q.From is { } from && q.ToExclusive is { } to &&
            from >= new DateOnly(2000, 1, 1) && to <= new DateOnly(2100, 1, 1) &&
            to.DayNumber - from.DayNumber is >= 1 and <= 90,
        _ => false
    };
}

public sealed class AdministrativeSeoHandler(ISeoOpsService seo, ISender sender, IConfiguration config)
    : IRequestHandler<GetAdministrativeSeoReport, ArticleOutcome>
{
    public async Task<ArticleOutcome> Handle(GetAdministrativeSeoReport q, CancellationToken ct)
    {
        if (!AdministrativeSeoAccess.Allowed(config, q.ClientId, q.Kind))
            return ArticleOutcome.Error(403, "administrative_report_denied");
        if (!AdministrativeSeoAccess.Valid(q))
            return ArticleOutcome.Error(422, "invalid_administrative_report");
        ArticleOutcome result;
        switch (q.Kind)
        {
            case AdministrativeSeoKind.Inventory:
                var inventory = await seo.GetSnapshotAsync(q.StaleDays, q.Take, ct);
                // Site-wide counts are explicitly administrative. Never expose other
                // workloads' inactive draft titles, slugs or content via this report.
                result = ArticleOutcome.Ok(new
                {
                    inventory.GeneratedAtUtc, inventory.ActiveBlogs, inventory.InactiveBlogs,
                    inventory.ActiveProducts, inventory.ActiveCategories, inventory.ActiveBrands,
                    inventory.WeakMetaCount, inventory.StaleBlogCount,
                    refresh_candidates = inventory.RefreshCandidates.Where(x => x.IsActive).Take(q.Take).ToArray()
                });
                break;
            case AdministrativeSeoKind.MetaAudit:
                result = ArticleOutcome.Ok(new { items = (await seo.GetMetaAuditAsync(q.Take, ct)).Take(q.Take).ToArray() });
                break;
            case AdministrativeSeoKind.Refresh:
                result = ArticleOutcome.Ok(new { items = (await seo.GetRefreshCandidatesAsync(q.StaleDays, q.Take, ct))
                    .Where(x => x.IsActive).Take(q.Take).ToArray() });
                break;
            case AdministrativeSeoKind.InternalLinks:
                var links = await seo.SuggestInternalLinksAsync(q.BlogId, q.Take, ct, publicOnly: true);
                result = links is null ? ArticleOutcome.Error(404, "not_found") : ArticleOutcome.Ok(links);
                break;
            case AdministrativeSeoKind.Settings:
                var settings = await sender.Send(new GetSeoSettingsQuery
                {
                    page = q.Page, pageSize = q.Take, OnlyActives = false, ByConfig = false
                }, ct);
                if (!settings.IsSuccess || settings.Data is null)
                    return ArticleOutcome.Error(503, "seo_settings_unavailable");
                result = ArticleOutcome.Ok(new
                {
                    page = q.Page, page_size = q.Take, total = settings.Data.TotalCount,
                    items = settings.Data.Records.Take(q.Take).Select(x => new
                    {
                        x.Id, x.RoutePath, x.MatchType, x.TitleFa, x.TitleEn,
                        x.DescriptionFa, x.DescriptionEn, x.KeywordsFa, x.KeywordsEn,
                        x.CanonicalPath, x.OgImageUrl, x.RobotsIndex, x.RobotsFollow, x.Priority, x.IsActive
                    }).ToArray()
                });
                break;
            case AdministrativeSeoKind.Health:
                // Operator-configured existing probe destinations only; no URL argument.
                // Do not return internal origins, raw exceptions, or response bodies.
                var health = await seo.ProbeHealthAsync(ct);
                result = ArticleOutcome.Ok(new
                {
                    health.CheckedAtUtc, health.IsHealthy, health.FailedCount,
                    checks = health.Checks.Select(x => new { x.Name, x.StatusCode, x.ElapsedMs, x.Ok }).ToArray()
                });
                break;
            case AdministrativeSeoKind.Analytics:
                var analytics = await sender.Send(new GetAnalyticsReportQuery(new AnalyticsReportFilter
                {
                    From = q.From, To = q.ToExclusive, GroupBy = "page", Size = 1
                }), ct);
                if (!analytics.IsSuccess || analytics.Data is null)
                    return ArticleOutcome.Error(503, "analytics_unavailable");
                var data = analytics.Data;
                // Aggregate only, no visitor IDs, paths, campaign strings, or raw event rows.
                result = ArticleOutcome.Ok(new
                {
                    data.From, data.ToExclusive, data.TimeZone, data.Totals, data.PreviousTotals, data.Daily
                });
                break;
            default:
                return ArticleOutcome.Error(422, "invalid_administrative_report");
        }
        return AdministrativeSeoAccess.Allowed(config, q.ClientId, q.Kind)
            ? result : ArticleOutcome.Error(403, "administrative_report_denied");
    }
}
