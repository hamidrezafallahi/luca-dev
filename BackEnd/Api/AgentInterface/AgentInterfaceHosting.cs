using global::Application.Capabilities.Catalog;
using global::Application.Capabilities.Content;
using Api.Security;
using Microsoft.AspNetCore.Authorization;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using System.ComponentModel;
using Microsoft.AspNetCore.DataProtection;

namespace Api.AgentInterface;

public static class AgentInterfaceHosting
{
    // One stateless SDK host, separate endpoint policies and request-local tool collections.
    public static bool AddPilot(IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        var publicEnabled = config.GetValue<bool>("AgentInterface:Enabled");
        var serviceEnabled = config.GetValue<bool>("AgentInterface:ServiceEnabled");
        var customerEnabled = config.GetValue<bool>("AgentInterface:CustomerEnabled");
        if (!publicEnabled && !serviceEnabled && !customerEnabled) return false;
        if (!env.IsDevelopment() && !env.IsStaging() &&
            !(env.IsProduction() && config.GetValue<bool>("AgentInterface:ProductionEnabled")))
            throw new InvalidOperationException("Agent interface requires Development/Staging or explicit Production activation.");
        if (publicEnabled) _ = ExpectedOrigin(config);
        if (customerEnabled && !config.GetValue<bool>("ServiceIdentity:Enabled"))
            throw new InvalidOperationException("Customer MCP requires service identity host.");
        if (customerEnabled) _ = CustomerOAuth.Resource(config);
        if (serviceEnabled && (!config.GetValue<bool>("ServiceIdentity:Enabled") ||
            !config.GetValue<bool>("ContentIntegration:Enabled") || ArticleApprovalAuthority.McpResource(config) is null))
            throw new InvalidOperationException("Workload MCP requires service identity, content integration and HTTPS issuer.");
        services.AddHttpContextAccessor();
        if (customerEnabled)
        {
            var protection = services.AddDataProtection();
            var directory = config["CustomerOAuth:DataProtectionKeyDirectory"];
            if (!string.IsNullOrWhiteSpace(directory))
            {
                if (!Path.IsPathFullyQualified(directory))
                    throw new InvalidOperationException("Checkout key directory must be an absolute path.");
                // Operator-owned persistent, access-restricted encrypted storage.
                // All replicas of this deployment must use the same key ring.
                protection.PersistKeysToFileSystem(new DirectoryInfo(directory))
                    .SetApplicationName("Luca.CustomerCheckout");
            }
        }
        services.AddMcpServer()
            .WithHttpTransport(o =>
            {
                o.SessionMode = HttpServerSessionMode.Stateless;
                o.ConfigureSessionOptions = async (http, options, ct) =>
                {
                    var tools = new McpServerPrimitiveCollection<McpServerTool>();
                    if (publicEnabled && http.Request.Path.Value == "/mcp")
                    {
                        tools.Add(McpServerTool.Create(typeof(PublicCatalogTools).GetMethod(nameof(PublicCatalogTools.SearchProducts))!,
                            target: null, options: new() { Services = http.RequestServices }));
                        foreach (var name in new[]
                        {
                            nameof(PublicDiscoveryTools.GetProductDetails),
                            nameof(PublicDiscoveryTools.ListCategories),
                            nameof(PublicDiscoveryTools.ListBrands),
                            nameof(PublicDiscoveryTools.GetProductSpecifications),
                            nameof(PublicDiscoveryTools.GetProductAvailability),
                            nameof(PublicDiscoveryTools.ListPublicOffers),
                            nameof(PublicDiscoveryTools.CompareProducts),
                            nameof(PublicDiscoveryTools.SearchArticles),
                            nameof(PublicDiscoveryTools.GetArticle),
                            nameof(PublicDiscoveryTools.ListShippingMethods),
                            nameof(PublicDiscoveryTools.GetFaq),
                            nameof(PublicDiscoveryTools.GetStoreInfo),
                            nameof(PublicDiscoveryTools.GetPageMetadata),
                        })
                            tools.Add(McpServerTool.Create(typeof(PublicDiscoveryTools).GetMethod(name)!,
                                target: null, options: new() { Services = http.RequestServices }));
                    }
                    else if (serviceEnabled && http.Request.Path.Value == ArticleApprovalAuthority.McpPath)
                        await WorkloadContentTools.AddAuthorizedTools(http, tools);
                    else if (customerEnabled && http.Request.Path.Value == CustomerOAuth.McpPath)
                        await CustomerMcpTools.AddAuthorizedTools(http, tools);
                    options.ToolCollection = tools;
                };
            });
        return true;
    }

    private static Uri ExpectedOrigin(IConfiguration config)
    {
        if (!Uri.TryCreate(config["AgentInterface:PublicOrigin"], UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("AgentInterface:PublicOrigin must be an HTTPS origin.");
        return uri;
    }

    public static void UseTransportGuard(WebApplication app)
    {
        var publicOrigin = app.Configuration.GetValue<bool>("AgentInterface:Enabled") ? ExpectedOrigin(app.Configuration) : null;
        var serviceResource = app.Configuration.GetValue<bool>("AgentInterface:ServiceEnabled") ? ArticleApprovalAuthority.McpResource(app.Configuration) : null;
        var customerResource = app.Configuration.GetValue<bool>("AgentInterface:CustomerEnabled") ? CustomerOAuth.Resource(app.Configuration) : null;
        app.Use(async (http, next) =>
        {
            var service = http.Request.Path.Value == ArticleApprovalAuthority.McpPath || http.Request.Path.Value == WorkloadContentTools.MetadataPath;
            var customer = http.Request.Path.Value == CustomerOAuth.McpPath || http.Request.Path.Value == CustomerOAuth.MetadataPath;
            if (http.Request.Path.StartsWithSegments("/mcp") || service || customer)
            {
                var expected = customer ? (customerResource == null ? null : new Uri(customerResource)) :
                    service ? (serviceResource == null ? null : new Uri(serviceResource)) : publicOrigin;
                if (expected is null) { http.Response.StatusCode = 404; return; }
                // Non-browser pilot: reject all Origin headers. Do not trust arbitrary forwarded hosts.
                if (!http.Request.IsHttps ||
                    !string.Equals(http.Request.Host.Host, expected.Host, StringComparison.OrdinalIgnoreCase) ||
                    (http.Request.Host.Port ?? 443) != expected.Port ||
                    http.Request.Headers.ContainsKey("Origin"))
                {
                    http.Response.StatusCode = 403;
                    return;
                }
                var size = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
                var maxBytes = service ? 1048576 : 32768;
                if (size is { IsReadOnly: false }) size.MaxRequestBodySize = maxBytes;
                if (http.Request.ContentLength > maxBytes)
                {
                    http.Response.StatusCode = 413;
                    return;
                }
                http.Response.Headers.CacheControl = "no-store";
                if ((service && http.Request.Path.Value == ArticleApprovalAuthority.McpPath) ||
                    (customer && http.Request.Path.Value == CustomerOAuth.McpPath))
                    http.Response.OnStarting(() =>
                    {
                        if (http.Response.StatusCode == 401)
                            http.Response.Headers.Append("WWW-Authenticate", $"Bearer resource_metadata=\"{expected.GetLeftPart(UriPartial.Authority)}{(customer ? CustomerOAuth.MetadataPath : WorkloadContentTools.MetadataPath)}\"");
                        return Task.CompletedTask;
                    });
            }
            await next(http);
        });
    }

    public static void MapPilot(WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("AgentInterface:ServiceEnabled"))
        {
            app.MapMcp(ArticleApprovalAuthority.McpPath).RequireAuthorization(ServiceIdentityPolicies.McpReadPolicy);
            app.MapGet(WorkloadContentTools.MetadataPath, () => Results.Json(new
            {
                resource = ArticleApprovalAuthority.McpResource(app.Configuration),
                authorization_servers = new[] { app.Configuration["ServiceIdentity:Issuer"] },
                scopes_supported = new[] { ServiceIdentityPolicies.ReadScope, ServiceIdentityPolicies.DraftScope, ServiceIdentityPolicies.PublishScope },
                bearer_methods_supported = new[] { "header" }
            })).AllowAnonymous();
        }
        if (app.Configuration.GetValue<bool>("AgentInterface:CustomerEnabled"))
        {
            app.MapMcp(CustomerOAuth.McpPath).RequireAuthorization(CustomerOAuth.McpPolicy);
            app.MapGet(CustomerOAuth.MetadataPath, () => Results.Json(new
            {
                resource = CustomerOAuth.Resource(app.Configuration),
                authorization_servers = new[] { app.Configuration["ServiceIdentity:Issuer"] },
                scopes_supported = CustomerOAuth.Scopes,
                bearer_methods_supported = new[] { "header" }
            })).AllowAnonymous();
        }
        if (!app.Configuration.GetValue<bool>("AgentInterface:Enabled")) return;
        app.MapMcp("/mcp").AllowAnonymous();
        app.MapGet("/api/capabilities/catalog/search", async (string? q, int? limit, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new SearchPublicProducts(q, limit ?? 10), ct);
            return Results.Json(result, statusCode: result.Ok ? 200 : 422);
        }).AllowAnonymous();
    }
}

[McpServerToolType]
public sealed class PublicCatalogTools
{
    [McpServerTool(Name = "search_products", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Search only publicly visible Luca products by name, category, brand or slug. Does not provide a price quote or buy anything.")]
    public static async Task<PublicCatalogResult> SearchProducts(
        ISender sender,
        [Description("Search term, 2 to 100 characters.")] string query,
        [Description("Maximum results, 1 to 20.")] int limit = 10,
        CancellationToken cancellationToken = default)
        => await sender.Send(new SearchPublicProducts(query, limit), cancellationToken);
}
