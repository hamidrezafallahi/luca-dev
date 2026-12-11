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

    [Fact]
    public void Disabled_pilot_registers_nothing()
    {
        var services = new ServiceCollection();
        Assert.False(AgentInterfaceHosting.AddPilot(services, new ConfigurationBuilder().Build(), null!));
        Assert.Empty(services);
    }

    [Fact]
    public async Task Remote_mcp_and_rest_share_catalog_handler_and_expose_only_read_tool()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AgentInterface:Enabled"] = "true",
            ["AgentInterface:PublicOrigin"] = "https://localhost/"
        });
        builder.Services.AddMediatR(o => o.RegisterServicesFromAssemblyContaining<AgentInterfaceTests>());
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
        Assert.Equal("search_products", Assert.Single(tools).Name);
        var result = await client.CallToolAsync("search_products", new Dictionary<string, object?> { ["query"] = "sample", ["limit"] = 2 });
        Assert.NotEqual(true, result.IsError);
        Assert.Contains("shared-test-product", System.Text.Json.JsonSerializer.Serialize(result));
    }
}

// Fake only the business boundary in transport tests; real query tested in PostgreSQL separately.
public sealed class AgentInterfaceFakeCatalogHandler : IRequestHandler<SearchPublicProducts, PublicCatalogResult>
{
    public Task<PublicCatalogResult> Handle(SearchPublicProducts request, CancellationToken ct) =>
        Task.FromResult(new PublicCatalogResult(true, null, [new PublicProduct(1, "shared-test-product", "test", "fa", "en", null)]));
}
