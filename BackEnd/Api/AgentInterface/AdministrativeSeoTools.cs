using Api.Security;
using global::Application.Capabilities.Administration;
using global::Application.Capabilities.Content;
using MediatR;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenIddict.Abstractions;
using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Api.AgentInterface;


[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpSeoInventoryRequest([property: JsonPropertyName("stale_days")] int StaleDays = 90, int Take = 20);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpSeoTakeRequest(int Take = 20);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpSeoLinksRequest([property: JsonPropertyName("article_id")] int ArticleId, int Take = 8);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpSeoSettingsRequest(int Page = 1, [property: JsonPropertyName("page_size")] int PageSize = 20);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpAnalyticsSummaryRequest(DateOnly? From,
    [property: JsonPropertyName("to_exclusive")] DateOnly? ToExclusive);

public static partial class WorkloadContentTools
{
    private static readonly (string Method, AdministrativeSeoKind Kind)[] AdministrativeTools =
    [
        (nameof(AdminInventory), AdministrativeSeoKind.Inventory),
        (nameof(AdminMetaAudit), AdministrativeSeoKind.MetaAudit),
        (nameof(AdminRefresh), AdministrativeSeoKind.Refresh),
        (nameof(AdminInternalLinks), AdministrativeSeoKind.InternalLinks),
        (nameof(AdminSettings), AdministrativeSeoKind.Settings),
        (nameof(AdminHealth), AdministrativeSeoKind.Health),
        (nameof(AdminAnalytics), AdministrativeSeoKind.Analytics)
    ];

    private static async Task<ClaimsPrincipal?> AdministrativeUser(HttpContext? http, AdministrativeSeoKind kind)
    {
        var user = await Authorized(http, ServiceIdentityPolicies.McpReadPolicy);
        if (http is null || user is null || user.GetClaim(Claims.Subject) is not { } client) return null;
        return AdministrativeSeoAccess.Allowed(http.RequestServices.GetRequiredService<IConfiguration>(), client, kind)
            ? user : null;
    }

    private static async Task AddAdministrativeSeoTools(HttpContext http, McpServerPrimitiveCollection<McpServerTool> tools)
    {
        // Reuse a single current grant check per discovery. Each invocation checks again.
        var user = await Authorized(http, ServiceIdentityPolicies.McpReadPolicy);
        if (user?.GetClaim(Claims.Subject) is not { } client) return;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        foreach (var (method, kind) in AdministrativeTools)
            if (AdministrativeSeoAccess.Allowed(config, client, kind))
                tools.Add(McpServerTool.Create(typeof(WorkloadContentTools).GetMethod(method)!,
                    target: null, options: new() { Services = http.RequestServices, SerializerOptions = Json }));
    }

    private static async Task<CallToolResult> RunAdminReport(IServiceProvider services, AdministrativeSeoKind kind,
        Func<string, GetAdministrativeSeoReport?> build, CancellationToken ct)
    {
        var http = Http(services);
        var user = await AdministrativeUser(http, kind);
        if (user is null) return Denied();
        var client = user.GetClaim(Claims.Subject)!;
        var request = build(client);
        if (request is null || !AdministrativeSeoAccess.Valid(request)) return Invalid();
        var outcome = await services.GetRequiredService<ISender>().Send(request, ct);
        var current = await AdministrativeUser(http, kind);
        if (current is null || current.GetClaim(Claims.Subject) != client) return Denied();
        if (JsonSerializer.SerializeToUtf8Bytes(outcome.Payload, Json).Length > DiscoveryPayloadLimit)
            return Result(ArticleOutcome.Error(422, "administrative_report_limit"), user, http);
        return Result(outcome, user, http);
    }

    [McpServerTool(Name = "get_admin_seo_inventory", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Site-wide SEO inventory counts and bounded public refresh candidates. Requires separate administrative grant.")]
    public static Task<CallToolResult> AdminInventory(IServiceProvider services, McpSeoInventoryRequest? request, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.Inventory, client => request is null ? null :
            new(client, AdministrativeSeoKind.Inventory, request.Take, request.StaleDays), cancellationToken);

    [McpServerTool(Name = "audit_article_metadata", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Read SEO title and description issues on active articles, up to 30. Suggestions are not edits.")]
    public static Task<CallToolResult> AdminMetaAudit(IServiceProvider services, McpSeoTakeRequest? request, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.MetaAudit, client => request is null ? null :
            new(client, AdministrativeSeoKind.MetaAudit, request.Take), cancellationToken);

    [McpServerTool(Name = "list_article_refresh_candidates", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("List stale active articles, age threshold 7–730 days, up to 20 results.")]
    public static Task<CallToolResult> AdminRefresh(IServiceProvider services, McpSeoInventoryRequest? request, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.Refresh, client => request is null ? null :
            new(client, AdministrativeSeoKind.Refresh, request.Take, request.StaleDays), cancellationToken);

    [McpServerTool(Name = "suggest_article_internal_links", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Suggest internal links for an active public article. No changes to content. Up to 20 results.")]
    public static Task<CallToolResult> AdminInternalLinks(IServiceProvider services, McpSeoLinksRequest? request, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.InternalLinks, client => request is null ? null :
            new(client, AdministrativeSeoKind.InternalLinks, request.Take, BlogId: request.ArticleId), cancellationToken);

    [McpServerTool(Name = "list_admin_seo_settings", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Inspect paginated site SEO configuration, including canonical and robots rules. No configuration edits.")]
    public static Task<CallToolResult> AdminSettings(IServiceProvider services, McpSeoSettingsRequest? request, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.Settings, client => request is null ? null :
            new(client, AdministrativeSeoKind.Settings, request.PageSize, Page: request.Page), cancellationToken);

    [McpServerTool(Name = "check_admin_seo_health", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Probe only server-configured site endpoints (sitemap, robots, llms, frontend and health). Requires separate probe grant. No caller-supplied URL.")]
    public static Task<CallToolResult> AdminHealth(IServiceProvider services, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.Health, client =>
            new(client, AdministrativeSeoKind.Health), cancellationToken);

    [McpServerTool(Name = "get_admin_analytics_summary", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpArticleResult))]
    [Description("Aggregate site analytics totals, previous period and daily series; from inclusive, to_exclusive exclusive, 1–90 days. Separate analytics grant; no event or visitor records.")]
    public static Task<CallToolResult> AdminAnalytics(IServiceProvider services, McpAnalyticsSummaryRequest? request, CancellationToken cancellationToken) =>
        RunAdminReport(services, AdministrativeSeoKind.Analytics, client => request is null ? null :
            new(client, AdministrativeSeoKind.Analytics, From: request.From, ToExclusive: request.ToExclusive), cancellationToken);
}
