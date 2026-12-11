using global::Application.Capabilities.Catalog;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Api.AgentInterface;

public static class AgentInterfaceHosting
{
    // Public, read-only pilot. Protected tools must have a separate OAuth resource-server
    // policy and per-use-case authorization. Do not register any content/cart/payment tool here.
    public static bool AddPilot(IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        if (!config.GetValue<bool>("AgentInterface:Enabled")) return false;
        if (!env.IsDevelopment() && !env.IsStaging())
            throw new InvalidOperationException("Agent interface pilot is limited to Development/Staging.");
        _ = ExpectedOrigin(config);
        services.AddMcpServer()
            .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<PublicCatalogTools>();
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
        var expected = ExpectedOrigin(app.Configuration);
        app.Use(async (http, next) =>
        {
            if (http.Request.Path.StartsWithSegments("/mcp"))
            {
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
                if (size is { IsReadOnly: false }) size.MaxRequestBodySize = 32768;
                if (http.Request.ContentLength > 32768)
                {
                    http.Response.StatusCode = 413;
                    return;
                }
                http.Response.Headers.CacheControl = "no-store";
            }
            await next(http);
        });
    }

    public static void MapPilot(WebApplication app)
    {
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
