using Api.AgentInterface;
using Application.Capabilities.Catalog;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using System.Net;
using Xunit;

namespace Application.Tests;

public sealed class AgentInterfaceTests
{
    [Theory]
    [InlineData("x", 10)]
    [InlineData("valid", 0)]
    [InlineData("valid", 21)]
    [InlineData("a\nb", 10)]
    public void Rejects_invalid_search(string query, int limit) =>
        Assert.False(PublicCatalogRules.IsValid(query, limit));

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 0)]
    [InlineData(0, 21)]
    public void Rejects_invalid_page(int afterId, int limit) =>
        Assert.False(PublicDiscoveryRules.Page(afterId, limit));

    [Theory]
    [InlineData("https://example.test/a")]
    [InlineData("//example.test/a")]
    [InlineData("products/../admin")]
    [InlineData("products/%2e%2e")]
    public void Rejects_invalid_metadata_path(string path) =>
        Assert.False(PublicDiscoveryRules.Route(path));

    [Theory]
    [InlineData("https://example.test/image.webp")]
    [InlineData("/uploads/../private")]
    [InlineData("/uploads/%2e%2e/private")]
    public void Rejects_unsafe_media_path(string path) =>
        Assert.Null(PublicDiscoveryRules.Media(path));

    [Fact]
    public void Disabled_pilot_registers_nothing()
    {
        var services = new ServiceCollection();
        Assert.False(AgentInterfaceHosting.AddPilot(services, new ConfigurationBuilder().Build(), null!));
        Assert.Empty(services);
    }

    [Theory]
    [InlineData(Environments.Production, false, false)]
    [InlineData(Environments.Production, true, true)]
    [InlineData("Custom", true, false)]
    public void Runtime_activation_requires_explicit_production_gate(string environment, bool optIn, bool accepted)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AgentInterface:Enabled"] = "true",
            ["AgentInterface:ProductionEnabled"] = optIn.ToString(),
            ["AgentInterface:PublicOrigin"] = "https://localhost/"
        }).Build();
        if (accepted)
            Assert.True(AgentInterfaceHosting.AddPilot(services, config, builder.Environment));
        else
        {
            Assert.Throws<InvalidOperationException>(() => AgentInterfaceHosting.AddPilot(services, config, builder.Environment));
            Assert.Empty(services);
        }
    }

    [Fact]
    public void Production_opt_in_alone_does_not_enable_resources_or_allow_http()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AgentInterface:ProductionEnabled"] = "true"
        }).Build();
        Assert.False(AgentInterfaceHosting.AddPilot(services, config, builder.Environment));
        Assert.Empty(services);
        config["AgentInterface:Enabled"] = "true";
        config["AgentInterface:PublicOrigin"] = "http://localhost/";
        Assert.Throws<InvalidOperationException>(() => AgentInterfaceHosting.AddPilot(services, config, builder.Environment));
    }

    [Fact]
    public async Task Remote_mcp_and_rest_share_catalog_handler_and_expose_only_public_read_tools()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AgentInterface:Enabled"] = "true",
            ["AgentInterface:PublicOrigin"] = "https://localhost/"
        });
        // Each test host owns its fake handlers; do not discover unrelated fixtures.
        builder.Services.AddMediatR(o =>
        {
            o.TypeEvaluator = type => type == typeof(AgentInterfaceFakeCatalogHandler) || type == typeof(AgentInterfaceFakeProductDetailsHandler);
            o.RegisterServicesFromAssemblyContaining<AgentInterfaceTests>();
        });
        Assert.True(AgentInterfaceHosting.AddPilot(builder.Services, builder.Configuration, builder.Environment));
        await using var app = builder.Build();
        AgentInterfaceHosting.UseTransportGuard(app);
        AgentInterfaceHosting.MapPilot(app);
        await app.StartAsync();
        using var http = app.GetTestClient();
        http.BaseAddress = new Uri("https://localhost/");
        using var rest = await http.GetAsync("/api/capabilities/catalog/search?q=sample&limit=2");
        Assert.Equal(HttpStatusCode.OK, rest.StatusCode);
        Assert.Contains("shared-test-product", await rest.Content.ReadAsStringAsync());
        using var denied = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        denied.Headers.Add("Origin", "https://unexpected.example");
        using var response = await http.SendAsync(denied);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var wrongHost = new HttpRequestMessage(HttpMethod.Post, "https://unexpected.example/mcp");
        using var wrongHostResponse = await http.SendAsync(wrongHost);
        Assert.Equal(HttpStatusCode.Forbidden, wrongHostResponse.StatusCode);
        var transport = new HttpClientTransport(new() { Endpoint = new Uri("https://localhost/mcp"), Name = "T05-CI" }, http);
        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();
        Assert.Equal(new[] { "compare_products", "get_article", "get_faq", "get_page_metadata", "get_product_availability", "get_product_details", "get_product_specifications", "get_store_info", "list_brands", "list_categories", "list_public_offers", "list_shipping_methods", "search_articles", "search_products" }, tools.Select(x => x.Name).Order().ToArray());
        Assert.All(tools, x => Assert.True(x.ProtocolTool.Annotations?.ReadOnlyHint == true));
        var result = await client.CallToolAsync("search_products", new Dictionary<string, object?> { ["query"] = "sample", ["limit"] = 2 });
        Assert.NotEqual(true, result.IsError);
        Assert.Contains("shared-test-product", System.Text.Json.JsonSerializer.Serialize(result));
        var detail = await client.CallToolAsync("get_product_details", new Dictionary<string, object?> { ["productId"] = 1 });
        Assert.NotEqual(true, detail.IsError);
        Assert.Contains("public-detail-fixture", System.Text.Json.JsonSerializer.Serialize(detail));
        var hidden = await client.CallToolAsync("get_product_details", new Dictionary<string, object?> { ["productId"] = 2 });
        Assert.Contains("not_found", System.Text.Json.JsonSerializer.Serialize(hidden));
    }
}

// Fake only the business boundary in transport tests; real query tested in PostgreSQL separately.
public sealed class AgentInterfaceFakeCatalogHandler : IRequestHandler<SearchPublicProducts, PublicCatalogResult>
{
    public Task<PublicCatalogResult> Handle(SearchPublicProducts request, CancellationToken ct) =>
        Task.FromResult(new PublicCatalogResult(true, null, [new PublicProduct(1, "shared-test-product", "test", "fa", "en", null)]));
}

public sealed class AgentInterfaceFakeProductDetailsHandler : IRequestHandler<GetPublicProduct, PublicDetail<ProductDetails>>
{
    public Task<PublicDetail<ProductDetails>> Handle(GetPublicProduct request, CancellationToken ct) =>
        Task.FromResult(request.ProductId == 1
            ? new PublicDetail<ProductDetails>(true, null, new ProductDetails(1, "public-detail-fixture", "sample", null, "fa", "en", null, null))
            : PublicDiscoveryRules.Missing<ProductDetails>());
}
