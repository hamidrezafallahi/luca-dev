using Api.AgentInterface;
using Api.Security;
using Application.Capabilities.Content;
using Application.Capabilities.Administration;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol;
using OpenIddict.Abstractions;
using Npgsql;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Application.Tests;

public sealed class ServiceIdentityMcpTests
{
    [ServiceIdentityPostgresFact]
    public async Task Actual_oauth_and_sdk_isolate_public_and_workload_resources_and_scopes()
    {
        var connection = Environment.GetEnvironmentVariable("T05_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("service_identity_ci", parsed.Database);
        var suffix = Guid.NewGuid().ToString("N");
        var legacy = "rest-" + suffix;
        var reader = "reader-" + suffix;
        var writer = "writer-" + suffix;
        const string resource = "https://localhost/mcp/service";
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceIdentity:Enabled"] = "true",
            ["ServiceIdentity:Issuer"] = "https://localhost/api/service-identity/",
            ["ConnectionStrings:ServiceIdentity"] = connection,
            ["ContentIntegration:Enabled"] = "true",
            ["AgentInterface:Enabled"] = "true",
            ["AgentInterface:PublicOrigin"] = "https://localhost/",
            ["AgentInterface:ServiceEnabled"] = "true",
            [$"ServiceIdentity:WorkloadMcpClients:{reader}"] = "true",
            [$"ServiceIdentity:WorkloadMcpClients:{writer}"] = "true"
        });
        // Each test host owns its fake handlers; do not discover unrelated fixtures.
        builder.Services.AddMediatR(o =>
        {
            o.TypeEvaluator = type => type == typeof(AgentInterfaceFakeCatalogHandler) || type == typeof(WorkloadMcpFakeHandler);
            o.RegisterServicesFromAssemblyContaining<ServiceIdentityMcpTests>();
        });
        Assert.True(builder.Services.AddServiceIdentity(builder.Configuration, builder.Environment));
        Assert.True(AgentInterfaceHosting.AddPilot(builder.Services, builder.Configuration, builder.Environment));
        await using var app = builder.Build();
        AgentInterfaceHosting.UseTransportGuard(app);
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapServiceIdentityEndpoints();
        AgentInterfaceHosting.MapPilot(app);
        await app.StartAsync();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await manager.CreateAsync(ServiceClientProvisioning.CreateDescriptor(legacy, secret, [ServiceIdentityPolicies.ReadScope]));
            await manager.CreateAsync(ServiceClientProvisioning.CreateDescriptor(reader, secret, [ServiceIdentityPolicies.ReadScope], resource));
            await manager.CreateAsync(ServiceClientProvisioning.CreateDescriptor(writer, secret,
                [ServiceIdentityPolicies.ReadScope, ServiceIdentityPolicies.DraftScope, ServiceIdentityPolicies.PublishScope], resource));
        }
        using var http = app.GetTestClient();
        http.BaseAddress = new Uri("https://localhost/");
        async Task<HttpResponseMessage> Exchange(string client, string scopes, string? target, string? credential = null)
        {
            var fields = new Dictionary<string, string> { ["grant_type"] = "client_credentials",
                ["client_id"] = client, ["client_secret"] = credential ?? secret, ["scope"] = scopes };
            if (target is not null) fields["resource"] = target;
            return await http.PostAsync(ServiceIdentityHosting.TokenPath, new FormUrlEncodedContent(fields));
        }
        async Task<string> Token(string client, string scopes, string? target, string? credential = null)
        {
            using var response = await Exchange(client, scopes, target, credential);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("access_token").GetString()!;
        }
        async Task<HttpResponseMessage> Raw(string path, string? token, string method = "tools/list", string args = "")
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path);
            req.Headers.Accept.ParseAdd("application/json, text/event-stream");
            req.Headers.Add("MCP-Protocol-Version", "2025-11-25");
            if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\"" + args + "}", Encoding.UTF8, "application/json");
            return await http.SendAsync(req);
        }
        using var metadata = await http.GetAsync(WorkloadContentTools.MetadataPath);
        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        using var metadataJson = JsonDocument.Parse(await metadata.Content.ReadAsStringAsync());
        Assert.Equal(resource, metadataJson.RootElement.GetProperty("resource").GetString());
        Assert.Equal("https://localhost/api/service-identity/", metadataJson.RootElement.GetProperty("authorization_servers")[0].GetString());
        using var authorizationMetadata = await http.GetAsync("/.well-known/oauth-authorization-server/api/service-identity/");
        Assert.Equal(HttpStatusCode.OK, authorizationMetadata.StatusCode);
        using var authorizationJson = JsonDocument.Parse(await authorizationMetadata.Content.ReadAsStringAsync());
        Assert.Equal("https://localhost/api/service-identity/", authorizationJson.RootElement.GetProperty("issuer").GetString());
        Assert.Equal("https://localhost/api/service-identity/token", authorizationJson.RootElement.GetProperty("token_endpoint").GetString());
        Assert.Contains("client_credentials", authorizationJson.RootElement.GetProperty("grant_types_supported").EnumerateArray().Select(x => x.GetString()));
        using var noToken = await Raw("/mcp/service", null);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Contains("resource_metadata", string.Join(",", noToken.Headers.WwwAuthenticate));
        using var noTarget = await Exchange(reader, ServiceIdentityPolicies.ReadScope, null);
        Assert.False(noTarget.IsSuccessStatusCode);
        using var wrongTarget = await Exchange(reader, ServiceIdentityPolicies.ReadScope, "https://localhost/other");
        Assert.False(wrongTarget.IsSuccessStatusCode);
        using var wrongGrant = await Exchange(legacy, ServiceIdentityPolicies.ReadScope, resource);
        Assert.False(wrongGrant.IsSuccessStatusCode);
        var legacyToken = await Token(legacy, ServiceIdentityPolicies.ReadScope, null);
        var readToken = await Token(reader, ServiceIdentityPolicies.ReadScope, resource);
        var fullToken = await Token(writer, string.Join(" ", ServiceIdentityPolicies.ReadScope, ServiceIdentityPolicies.DraftScope, ServiceIdentityPolicies.PublishScope), resource);
        using var legacyDenied = await Raw("/mcp/service", legacyToken);
        Assert.Equal(HttpStatusCode.Forbidden, legacyDenied.StatusCode);
        using (var req = new HttpRequestMessage(HttpMethod.Get, ServiceIdentityHosting.ProbePath))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", readToken);
            using var denied = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var publicHttp = app.GetTestClient();
        publicHttp.BaseAddress = new Uri("https://localhost/");
        await using var publicMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri("https://localhost/mcp"), Name = "public-test" }, publicHttp));
        Assert.Equal(new[] { "compare_products", "get_article", "get_faq", "get_page_metadata", "get_product_availability", "get_product_details", "get_product_specifications", "get_store_info", "list_brands", "list_categories", "list_public_offers", "list_shipping_methods", "search_articles", "search_products" }, (await publicMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        using var readerHttp = app.GetTestClient();
        readerHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readToken);
        await using var readMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(resource), Name = "reader-test" }, readerHttp));
        Assert.Equal(new[] { "content_health", "get_operation_status" }, (await readMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        var health = await readMcp.CallToolAsync("content_health", new Dictionary<string, object?>());
        Assert.NotEqual(true, health.IsError);
        Assert.Equal(WorkloadContentTools.Profile, health.StructuredContent!.Value.GetProperty("profile").GetString());
        Assert.Equal(reader, health.StructuredContent.Value.GetProperty("payload").GetProperty("client_id").GetString());
        Assert.Equal(reader, health.StructuredContent.Value.GetProperty("client_id").GetString());
        Assert.Equal(resource, health.StructuredContent.Value.GetProperty("resource").GetString());
        // Direct tool calls with insufficient scope cannot reach the business handler.
        using var direct = await Raw("/mcp/service", readToken, "tools/call",
            ",\"params\":{\"name\":\"publish_article\",\"arguments\":{}}");
        Assert.DoesNotContain("fake-publish-dispatched", await direct.Content.ReadAsStringAsync());
        using var writerHttp = app.GetTestClient();
        writerHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fullToken);
        await using var writeMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(resource), Name = "writer-test" }, writerHttp));
        var listedTools = await writeMcp.ListToolsAsync();
        Assert.Equal(new[] { "content_health", "create_article_draft", "get_operation_status", "publish_article" },
            listedTools.Select(t => t.Name).Order().ToArray());
        // The published schema must expose only the typed request, never service dependencies.
        var publishSchema = listedTools.Single(t => t.Name == "publish_article").ProtocolTool.InputSchema;
        Assert.Equal("request", Assert.Single(publishSchema.GetProperty("properties").EnumerateObject()).Name);
        var requestSchema = publishSchema.GetProperty("properties").GetProperty("request");
        Assert.Contains("idempotency_key", requestSchema.GetRawText());
        Assert.Contains("article_id", requestSchema.GetRawText());
        // A new client learns the payload from discovery, without repository fixtures.
        var draftSchema = listedTools.Single(t => t.Name == "create_article_draft").ProtocolTool.InputSchema;
        var discoveredExample = draftSchema.GetProperty("examples")[0].GetProperty("request")
            .Deserialize<McpDraftRequest>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var draft = discoveredExample.Input! with { Slug = "discovered-" + suffix,
            ContentId = "content-" + suffix, IntentId = "intent-" + suffix };
        ArticleValidation.NormalizeDraft(draft);
        var draftArgs = new Dictionary<string, object?> { ["request"] = new { idempotency_key = "draft-" + suffix,
            input = JsonSerializer.SerializeToElement(draft, new JsonSerializerOptions(JsonSerializerDefaults.Web)) } };
        var created = await writeMcp.CallToolAsync("create_article_draft", draftArgs);
        Assert.NotEqual(true, created.IsError);
        Assert.Equal(201, created.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        Assert.Equal(writer, created.StructuredContent.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var unsigned = await writeMcp.CallToolAsync("publish_article", new Dictionary<string, object?> { ["request"] = new {
            idempotency_key = "publish-" + suffix, article_id = 1, input = new { revision = 1, content_hash = new string('a',64),
                snapshot_hash = new string('b',64), intent_id = "fixture" } } });
        Assert.True(unsigned.IsError);
        Assert.Equal(403, unsigned.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        // Validly shaped signed arguments must not dispatch when the caller lacks publish scope,
        // and caller-supplied identity must not substitute for the authenticated client.
        var approval = new SignedArticleApproval("fixture", "fixture-approval", "fixture-owner", 1, "1", 1, 2, "fixture-not-a-valid-signature");
        Dictionary<string, object?> Signed(string? assertedClient) => new() { ["request"] = new { idempotency_key = "publish-" + suffix,
            article_id = 1, input = JsonSerializer.SerializeToElement(new ArticleRevisionInput(1, new string('a',64),
                new string('b',64), "fixture", assertedClient, approval), new JsonSerializerOptions(JsonSerializerDefaults.Web)) } };
        try
        {
            var forbidden = await readMcp.CallToolAsync("publish_article", Signed(null));
            Assert.True(forbidden.IsError);
            Assert.DoesNotContain("fake-publish-dispatched", JsonSerializer.Serialize(forbidden));
        }
        catch (McpException) { /* SDK reports absent/unauthorized tool at protocol level. */ }
        var spoofed = await writeMcp.CallToolAsync("publish_article", Signed(reader));
        Assert.True(spoofed.IsError);
        Assert.Equal(422, spoofed.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        var dispatched = await writeMcp.CallToolAsync("publish_article", Signed(null));
        // Fake handler only: real RSA is checked in ArticleIntegrationPostgresTests.
        Assert.NotEqual(true, dispatched.IsError);
        Assert.Equal(writer, dispatched.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var absent = await writeMcp.CallToolAsync("get_operation_status", new Dictionary<string, object?>
            { ["request"] = new { operation_key = "publish-" + suffix } });
        Assert.True(absent.IsError);
        Assert.Equal(404, absent.StructuredContent!.Value.GetProperty("status_code").GetInt32());

        // 11A: the four-tool Studio profile is unchanged by default. A separate
        // explicitly opted-in reader can discover the extension; direct calls
        // from the unconfigured writer cannot dispatch even with all v1 scopes.
        const string extensionArgs = ",\"params\":{\"name\":\"get_owned_article_status\",\"arguments\":{\"request\":{\"article_id\":1}}}";
        using var unconfigured = await Raw("/mcp/service", fullToken, "tools/call", extensionArgs);
        Assert.DoesNotContain("fake-owned-article-dispatched", await unconfigured.Content.ReadAsStringAsync());
        builder.Configuration[$"ContentIntegration:ExtendedMcpReadClients:{reader}"] = "true";
        Assert.Equal(new[] { "content_health", "get_operation_status", "get_owned_article_details", "get_owned_article_status", "list_owned_articles", "search_owned_articles" },
            (await readMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        Assert.Equal(new[] { "content_health", "create_article_draft", "get_operation_status", "publish_article" },
            (await writeMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        var owned = await readMcp.CallToolAsync("get_owned_article_status", new Dictionary<string, object?>
            { ["request"] = new { article_id = 1 } });
        Assert.NotEqual(true, owned.IsError);
        Assert.Equal(reader, owned.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var invalidOwned = await readMcp.CallToolAsync("get_owned_article_status", new Dictionary<string, object?>
            { ["request"] = new { article_id = 0 } });
        Assert.True(invalidOwned.IsError);
        Assert.Equal(422, invalidOwned.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        using var forgedOwned = await Raw("/mcp/service", readToken, "tools/call",
            ",\"params\":{\"name\":\"get_owned_article_status\",\"arguments\":{\"request\":{\"article_id\":1,\"client_id\":\"forged\"}}}");
        Assert.DoesNotContain("fake-owned-article-dispatched", await forgedOwned.Content.ReadAsStringAsync());
        // 11A.2: scope/opt-in checked for every new tool; no unknown nested identity.
        var list = await readMcp.CallToolAsync("list_owned_articles", new Dictionary<string, object?>
            { ["request"] = new { page_size = 2, status = "draft" } });
        Assert.NotEqual(true, list.IsError);
        Assert.Equal(reader, list.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var search = await readMcp.CallToolAsync("search_owned_articles", new Dictionary<string, object?>
            { ["request"] = new { query = "test", after_article_id = 1 } });
        Assert.NotEqual(true, search.IsError);
        Assert.Equal("test", search.StructuredContent!.Value.GetProperty("payload").GetProperty("query").GetString());
        var details = await readMcp.CallToolAsync("get_owned_article_details", new Dictionary<string, object?>
            { ["request"] = new { article_id = 1, locale = "fa" } });
        Assert.NotEqual(true, details.IsError);
        Assert.Equal(reader, details.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        foreach (var (tool, args) in new (string, object)[]
        {
            ("list_owned_articles", new { page_size = 21 }),
            ("list_owned_articles", new { after_article_id = -1 }),
            ("list_owned_articles", new { status = "unknown" }),
            ("search_owned_articles", new { query = new string('x', 129) }),
            ("search_owned_articles", new { query = " " }),
            ("get_owned_article_details", new { article_id = 1, locale = "xx" })
        })
        {
            var invalid = await readMcp.CallToolAsync(tool, new Dictionary<string, object?> { ["request"] = args });
            Assert.True(invalid.IsError);
            Assert.Equal(422, invalid.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        }
        const string discoveryArgs = ",\"params\":{\"name\":\"search_owned_articles\",\"arguments\":{\"request\":{\"query\":\"test\"}}}";
        using var unconfiguredDiscovery = await Raw("/mcp/service", fullToken, "tools/call", discoveryArgs);
        Assert.DoesNotContain("fake-discovery-dispatched", await unconfiguredDiscovery.Content.ReadAsStringAsync());
        using var forgedDiscovery = await Raw("/mcp/service", readToken, "tools/call",
            ",\"params\":{\"name\":\"search_owned_articles\",\"arguments\":{\"request\":{\"query\":\"test\",\"client_id\":\"forged\"}}}");
        Assert.DoesNotContain("fake-discovery-dispatched", await forgedDiscovery.Content.ReadAsStringAsync());
        using var noDiscoveryToken = await Raw("/mcp/service", null, "tools/call", discoveryArgs);
        Assert.Equal(HttpStatusCode.Unauthorized, noDiscoveryToken.StatusCode);
        // An oversized application payload fails closed rather than becoming an oversized MCP response.
        var oversized = await readMcp.CallToolAsync("get_owned_article_details", new Dictionary<string, object?>
            { ["request"] = new { article_id = int.MaxValue } });
        Assert.True(oversized.IsError);
        Assert.Equal(422, oversized.StructuredContent!.Value.GetProperty("status_code").GetInt32());

        var inFlight = await readMcp.CallToolAsync("search_owned_articles", new Dictionary<string, object?>
            { ["request"] = new { query = "fixture-revoke" } });
        Assert.True(inFlight.IsError);
        Assert.Equal(403, inFlight.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        Assert.DoesNotContain("fake-discovery-dispatched", JsonSerializer.Serialize(inFlight));
        Assert.Null(builder.Configuration[$"ContentIntegration:ExtendedMcpReadClients:{reader}"]);
        using var removedDiscovery = await Raw("/mcp/service", readToken, "tools/call", discoveryArgs);
        Assert.DoesNotContain("fake-discovery-dispatched", await removedDiscovery.Content.ReadAsStringAsync());
        using var removedExtension = await Raw("/mcp/service", readToken, "tools/call", extensionArgs);
        Assert.DoesNotContain("fake-owned-article-dispatched", await removedExtension.Content.ReadAsStringAsync());

        // 11A.3: opt-in revision writes require BOTH read and draft grants.
        var revisionInput = draft with { Revision = 2, Slug = "revision-" + suffix, IntentId = "revision-" + suffix };
        Dictionary<string, object?> RevisionArgs(string key, int baseRevision = 1) => new()
        {
            ["request"] = new { idempotency_key = key, base_article_id = 1, base_revision = baseRevision,
                base_snapshot_hash = new string('b', 64), input = JsonSerializer.SerializeToElement(revisionInput,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)) }
        };
        string RevisionCall(Dictionary<string, object?> args) => ",\"params\":" +
            JsonSerializer.Serialize(new { name = "create_owned_article_revision", arguments = args });
        using var revisionNotEnabled = await Raw("/mcp/service", fullToken, "tools/call", RevisionCall(RevisionArgs("revision-" + suffix)));
        Assert.DoesNotContain("fake-revision-dispatched", await revisionNotEnabled.Content.ReadAsStringAsync());
        builder.Configuration[$"ContentIntegration:ExtendedMcpRevisionClients:{reader}"] = "true";
        builder.Configuration[$"ContentIntegration:ExtendedMcpRevisionClients:{writer}"] = "true";
        Assert.DoesNotContain((await readMcp.ListToolsAsync()).Select(t => t.Name), x => x == "create_owned_article_revision");
        using var readOnlyRevision = await Raw("/mcp/service", readToken, "tools/call", RevisionCall(RevisionArgs("revision-" + suffix)));
        Assert.DoesNotContain("fake-revision-dispatched", await readOnlyRevision.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "content_health", "create_article_draft", "create_owned_article_revision", "get_operation_status", "publish_article" },
            (await writeMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        var revised = await writeMcp.CallToolAsync("create_owned_article_revision", RevisionArgs("revision-" + suffix));
        Assert.NotEqual(true, revised.IsError);
        Assert.Equal(201, revised.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        Assert.Equal(writer, revised.StructuredContent.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var wrongKey = await writeMcp.CallToolAsync("create_owned_article_revision", RevisionArgs("draft-" + suffix));
        Assert.True(wrongKey.IsError);
        Assert.Equal(422, wrongKey.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        var wrongSequence = await writeMcp.CallToolAsync("create_owned_article_revision", RevisionArgs("revision-" + suffix, 2));
        Assert.True(wrongSequence.IsError);
        Assert.Equal(422, wrongSequence.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        var forgedRevision = RevisionCall(RevisionArgs("revision-" + suffix)).Replace("\"base_article_id\":1", "\"base_article_id\":1,\"client_id\":\"forged\"");
        using var forgedRevisionResponse = await Raw("/mcp/service", fullToken, "tools/call", forgedRevision);
        Assert.DoesNotContain("fake-revision-dispatched", await forgedRevisionResponse.Content.ReadAsStringAsync());
        builder.Configuration[$"ContentIntegration:ExtendedMcpRevisionClients:{writer}"] = null;
        builder.Configuration[$"ContentIntegration:ExtendedMcpRevisionClients:{reader}"] = null;
        using var removedRevision = await Raw("/mcp/service", fullToken, "tools/call", RevisionCall(RevisionArgs("revision-" + suffix)));
        Assert.DoesNotContain("fake-revision-dispatched", await removedRevision.Content.ReadAsStringAsync());
        var reconcileRevision = await writeMcp.CallToolAsync("get_operation_status", new Dictionary<string, object?>
            { ["request"] = new { operation_key = "revision-" + suffix } });
        Assert.True(reconcileRevision.IsError);
        Assert.Equal(404, reconcileRevision.StructuredContent!.Value.GetProperty("status_code").GetInt32());

        // Lifecycle is a separate opt-in, requires current publish AND read grants.
        var lifecycleArgs = new Dictionary<string, object?> { ["request"] = new { article_id = 1 } };
        string LifecycleCall(string name, Dictionary<string, object?> args) => ",\"params\":" +
            JsonSerializer.Serialize(new { name, arguments = args });
        using var disabledLifecycle = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("preview_owned_article_publication", lifecycleArgs));
        Assert.DoesNotContain("fake-lifecycle-preview", await disabledLifecycle.Content.ReadAsStringAsync());
        builder.Configuration[$"ContentIntegration:ExtendedMcpLifecycleClients:{reader}"] = "true";
        builder.Configuration[$"ContentIntegration:ExtendedMcpLifecycleClients:{writer}"] = "true";
        Assert.DoesNotContain((await readMcp.ListToolsAsync()).Select(t => t.Name), x => x == "publish_owned_article_revision");
        Assert.Equal(new[] { "content_health", "create_article_draft", "get_operation_status", "preview_owned_article_publication",
            "publish_article", "publish_owned_article_revision" }, (await writeMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        var lifecyclePreview = await writeMcp.CallToolAsync("preview_owned_article_publication", lifecycleArgs);
        Assert.NotEqual(true, lifecyclePreview.IsError);
        Assert.Equal(writer, lifecyclePreview.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        Dictionary<string, object?> LifecyclePublish(string? client, bool signed, string prefix = "replace-") => new()
        {
            ["request"] = new { idempotency_key = prefix + suffix, article_id = 1,
                input = new { revision = 2, content_hash = new string('a',64), snapshot_hash = new string('b',64),
                    intent_id = "fixture", client_id = client, approval = signed ? approval : null } }
        };
        var unsignedLifecycle = await writeMcp.CallToolAsync("publish_owned_article_revision", LifecyclePublish(null, false));
        Assert.True(unsignedLifecycle.IsError);
        Assert.Equal(403, unsignedLifecycle.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        var forgedLifecycle = await writeMcp.CallToolAsync("publish_owned_article_revision", LifecyclePublish(reader, true));
        Assert.True(forgedLifecycle.IsError);
        Assert.Equal(422, forgedLifecycle.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        var wrongLifecycleKey = await writeMcp.CallToolAsync("publish_owned_article_revision", LifecyclePublish(null, true, "publish-"));
        Assert.True(wrongLifecycleKey.IsError);
        Assert.Equal(422, wrongLifecycleKey.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        using var readerLifecycle = await Raw("/mcp/service", readToken, "tools/call",
            LifecycleCall("publish_owned_article_revision", LifecyclePublish(null, true)));
        Assert.DoesNotContain("fake-lifecycle-publish", await readerLifecycle.Content.ReadAsStringAsync());
        var lifecyclePublish = await writeMcp.CallToolAsync("publish_owned_article_revision", LifecyclePublish(null, true));
        Assert.NotEqual(true, lifecyclePublish.IsError);
        Assert.Equal(writer, lifecyclePublish.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        builder.Configuration[$"ContentIntegration:ExtendedMcpLifecycleClients:{reader}"] = null;
        builder.Configuration[$"ContentIntegration:ExtendedMcpLifecycleClients:{writer}"] = null;
        using var removedLifecycle = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("publish_owned_article_revision", LifecyclePublish(null, true)));
        Assert.DoesNotContain("fake-lifecycle-publish", await removedLifecycle.Content.ReadAsStringAsync());
        var lifecycleReconcile = await writeMcp.CallToolAsync("get_operation_status", new Dictionary<string, object?>
            { ["request"] = new { operation_key = "replace-" + suffix } });
        Assert.True(lifecycleReconcile.IsError);
        Assert.Equal(404, lifecycleReconcile.StructuredContent!.Value.GetProperty("status_code").GetInt32());

        // 11A.5: separate opt-in, read tools versus revision writes.
        var assetReadArgs = new Dictionary<string, object?> { ["request"] = new { article_id = 1, include_thumbnail = true } };
        using var assetDisabled = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("get_owned_article_assets", assetReadArgs));
        Assert.DoesNotContain("fake-asset-read", await assetDisabled.Content.ReadAsStringAsync());
        builder.Configuration[$"ContentIntegration:ExtendedMcpAssetClients:{reader}"] = "true";
        builder.Configuration[$"ContentIntegration:ExtendedMcpAssetClients:{writer}"] = "true";
        builder.Configuration[$"ContentIntegration:ExtendedMcpRevisionClients:{writer}"] = "true";
        Assert.Contains((await readMcp.ListToolsAsync()).Select(t => t.Name), x => x == "list_allowed_article_tags");
        Assert.DoesNotContain((await readMcp.ListToolsAsync()).Select(t => t.Name), x => x == "create_owned_article_revision_with_assets");
        var readAssets = await readMcp.CallToolAsync("get_owned_article_assets", assetReadArgs);
        Assert.NotEqual(true, readAssets.IsError);
        Assert.Equal(reader, readAssets.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var allowedTags = await readMcp.CallToolAsync("list_allowed_article_tags", new Dictionary<string, object?>());
        Assert.NotEqual(true, allowedTags.IsError);
        Dictionary<string, object?> AssetArgs(int[] ids) => new()
        {
            ["request"] = new { idempotency_key = "revision-asset-" + suffix, base_article_id = 1, base_revision = 1,
                base_snapshot_hash = new string('b', 64), input = JsonSerializer.SerializeToElement(revisionInput,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)), assets = new { tag_ids = ids } }
        };
        var invalidAssets = await writeMcp.CallToolAsync("create_owned_article_revision_with_assets", AssetArgs([1, 1]));
        Assert.True(invalidAssets.IsError);
        Assert.Equal(422, invalidAssets.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        using var readOnlyAssets = await Raw("/mcp/service", readToken, "tools/call",
            LifecycleCall("create_owned_article_revision_with_assets", AssetArgs([1])));
        Assert.DoesNotContain("fake-asset-write", await readOnlyAssets.Content.ReadAsStringAsync());
        using var forgedAssets = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("create_owned_article_revision_with_assets", AssetArgs([1])).Replace("\"tag_ids\":[1]", "\"tag_ids\":[1],\"thumbnail_url\":\"https://invalid.example\""));
        Assert.DoesNotContain("fake-asset-write", await forgedAssets.Content.ReadAsStringAsync());
        var createdAssets = await writeMcp.CallToolAsync("create_owned_article_revision_with_assets", AssetArgs([1]));
        Assert.NotEqual(true, createdAssets.IsError);
        Assert.Equal(writer, createdAssets.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        Assert.Contains("fake-asset-write", createdAssets.StructuredContent.Value.GetRawText());
        builder.Configuration[$"ContentIntegration:ExtendedMcpAssetClients:{reader}"] = null;
        builder.Configuration[$"ContentIntegration:ExtendedMcpAssetClients:{writer}"] = null;
        builder.Configuration[$"ContentIntegration:ExtendedMcpRevisionClients:{writer}"] = null;
        using var assetRemoved = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("create_owned_article_revision_with_assets", AssetArgs([1])));
        Assert.DoesNotContain("fake-asset-write", await assetRemoved.Content.ReadAsStringAsync());

        // 11B: administrative reports are not implicit in article read/write scopes.
        var inventoryArgs = new Dictionary<string, object?> { ["request"] = new { take = 5, stale_days = 90 } };
        using var adminDisabled = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("get_admin_seo_inventory", inventoryArgs));
        Assert.DoesNotContain("fake-admin-report", await adminDisabled.Content.ReadAsStringAsync());
        builder.Configuration[$"AgentInterface:AdministrativeSeoClients:{reader}"] = "true";
        Assert.Equal(new[] { "audit_article_metadata", "content_health", "get_admin_seo_inventory", "get_operation_status",
            "list_admin_seo_settings", "list_article_refresh_candidates", "suggest_article_internal_links" },
            (await readMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        var adminInventory = await readMcp.CallToolAsync("get_admin_seo_inventory", inventoryArgs);
        Assert.NotEqual(true, adminInventory.IsError);
        Assert.Equal(reader, adminInventory.StructuredContent!.Value.GetProperty("payload").GetProperty("client_id").GetString());
        var badTake = await readMcp.CallToolAsync("get_admin_seo_inventory",
            new Dictionary<string, object?> { ["request"] = new { take = 21 } });
        Assert.True(badTake.IsError);
        Assert.Equal(422, badTake.StructuredContent!.Value.GetProperty("status_code").GetInt32());
        using var forgedAdmin = await Raw("/mcp/service", readToken, "tools/call",
            LifecycleCall("get_admin_seo_inventory", inventoryArgs).Replace("\"take\":5", "\"take\":5,\"client_id\":\"forged\""));
        Assert.DoesNotContain("fake-admin-report", await forgedAdmin.Content.ReadAsStringAsync());
        using var otherAdmin = await Raw("/mcp/service", fullToken, "tools/call",
            LifecycleCall("get_admin_seo_inventory", inventoryArgs));
        Assert.DoesNotContain("fake-admin-report", await otherAdmin.Content.ReadAsStringAsync());
        var analyticsArgs = new Dictionary<string, object?> { ["request"] = new { from = "2026-01-01", to_exclusive = "2026-02-01" } };
        using var analyticsDenied = await Raw("/mcp/service", readToken, "tools/call",
            LifecycleCall("get_admin_analytics_summary", analyticsArgs));
        Assert.DoesNotContain("fake-admin-report", await analyticsDenied.Content.ReadAsStringAsync());
        builder.Configuration[$"AgentInterface:AdministrativeAnalyticsClients:{reader}"] = "true";
        builder.Configuration[$"AgentInterface:AdministrativeSeoProbeClients:{reader}"] = "true";
        Assert.Contains((await readMcp.ListToolsAsync()).Select(t => t.Name), x => x == "get_admin_analytics_summary");
        var analyticsSummary = await readMcp.CallToolAsync("get_admin_analytics_summary", analyticsArgs);
        Assert.NotEqual(true, analyticsSummary.IsError);
        var probe = await readMcp.CallToolAsync("check_admin_seo_health", new Dictionary<string, object?>());
        Assert.NotEqual(true, probe.IsError);
        builder.Configuration[$"AgentInterface:AdministrativeSeoClients:{reader}"] = null;
        builder.Configuration[$"AgentInterface:AdministrativeAnalyticsClients:{reader}"] = null;
        builder.Configuration[$"AgentInterface:AdministrativeSeoProbeClients:{reader}"] = null;
        using var adminRemoved = await Raw("/mcp/service", readToken, "tools/call",
            LifecycleCall("get_admin_seo_inventory", inventoryArgs));
        Assert.DoesNotContain("fake-admin-report", await adminRemoved.Content.ReadAsStringAsync());

        // Removing the operator marker is not a downgrade to REST when the DB grant remains.
        builder.Configuration[$"ServiceIdentity:WorkloadMcpClients:{writer}"] = null;
        using var fallback = await Exchange(writer, ServiceIdentityPolicies.ReadScope, null);
        Assert.False(fallback.IsSuccessStatusCode);
        using var missingMarker = await Raw("/mcp/service", fullToken);
        Assert.Equal(HttpStatusCode.Forbidden, missingMarker.StatusCode);
        // Remove the resource permission while token is still valid. No read/list/call allowed.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var existing = (await manager.FindByClientIdAsync(reader))!;
            var descriptor = new OpenIddictApplicationDescriptor();
            await manager.PopulateAsync(descriptor, existing);
            descriptor.Permissions.Remove(Permissions.Prefixes.Resource + resource);
            await manager.UpdateAsync(existing, descriptor);
        }
        using var revoked = await Raw("/mcp/service", readToken);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);

        // Distinguish grant removal (403) from revocation of a bearer token.
        // Restore only the synthetic writer marker removed by this test.
        builder.Configuration[$"ServiceIdentity:WorkloadMcpClients:{writer}"] = "true";
        var beforeRotation = await writeMcp.CallToolAsync("content_health", new Dictionary<string, object?>());
        Assert.NotEqual(true, beforeRotation.IsError);
        Assert.Equal(writer, beforeRotation.StructuredContent!.Value.GetProperty("client_id").GetString());

        // Mirror the operator rotation manager operations without a process-wide
        // environment variable, which could interfere with parallel tests.
        var replacementSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            var existing = (await manager.FindByClientIdAsync(writer))!;
            await manager.UpdateAsync(existing, replacementSecret);
            await tokens.RevokeByApplicationIdAsync((await manager.GetIdAsync(existing))!);
        }
        using var oldCredential = await Exchange(writer, ServiceIdentityPolicies.ReadScope, resource);
        Assert.Contains(oldCredential.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized });
        using (var error = JsonDocument.Parse(await oldCredential.Content.ReadAsStringAsync()))
        {
            Assert.Equal(Errors.InvalidClient, error.RootElement.GetProperty("error").GetString());
            Assert.False(error.RootElement.TryGetProperty("access_token", out _));
        }
        const string healthArgs = ",\"params\":{\"name\":\"content_health\",\"arguments\":{}}";
        using var oldList = await Raw("/mcp/service", fullToken);
        Assert.Equal(HttpStatusCode.Unauthorized, oldList.StatusCode);
        using var oldCall = await Raw("/mcp/service", fullToken, "tools/call", healthArgs);
        Assert.Equal(HttpStatusCode.Unauthorized, oldCall.StatusCode);

        var replacementToken = await Token(writer, ServiceIdentityPolicies.ReadScope, resource, replacementSecret);
        using var replacementHttp = app.GetTestClient();
        replacementHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", replacementToken);
        await using var replacementMcp = await McpClient.CreateAsync(new HttpClientTransport(
            new() { Endpoint = new Uri(resource), Name = "rotated-writer-test" }, replacementHttp));
        Assert.Equal(new[] { "content_health", "get_operation_status" },
            (await replacementMcp.ListToolsAsync()).Select(t => t.Name).Order().ToArray());
        var replacementHealth = await replacementMcp.CallToolAsync("content_health", new Dictionary<string, object?>());
        Assert.NotEqual(true, replacementHealth.IsError);
        Assert.Equal(writer, replacementHealth.StructuredContent!.Value.GetProperty("client_id").GetString());
        Assert.Equal(resource, replacementHealth.StructuredContent.Value.GetProperty("resource").GetString());

        // Exercise the real operator revoke path; retain the client record,
        // clear current permissions and revoke stored token entries.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceIdentity:Provision:ClientId"] = writer
            }).Build();
            await ServiceClientProvisioning.RunAsync("revoke", config, manager, tokens,
                scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("T05McpTest"));
        }
        using var revokedCredential = await Exchange(writer, ServiceIdentityPolicies.ReadScope, resource, replacementSecret);
        Assert.Contains(revokedCredential.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized });
        using (var error = JsonDocument.Parse(await revokedCredential.Content.ReadAsStringAsync()))
        {
            Assert.False(error.RootElement.TryGetProperty("access_token", out _));
            Assert.False(string.IsNullOrWhiteSpace(error.RootElement.GetProperty("error").GetString()));
        }
        using var revokedList = await Raw("/mcp/service", replacementToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedList.StatusCode);
        using var revokedCall = await Raw("/mcp/service", replacementToken, "tools/call", healthArgs);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedCall.StatusCode);
        using var stillRevoked = await Raw("/mcp/service", fullToken);
        Assert.Equal(HttpStatusCode.Unauthorized, stillRevoked.StatusCode);
    }
}

// Fake only the application handler boundary. Actual OAuth, PostgreSQL identity DB, SDK,
// HTTP transport, scope/resource authorization and structured serialization are exercised above.
// Real article transactions/signature verification use ArticleIntegrationPostgresTests.
public sealed class WorkloadMcpFakeHandler(IConfiguration config) :
    IRequestHandler<GetArticleIntegrationHealth, ArticleOutcome>,
    IRequestHandler<CreateArticleDraft, ArticleOutcome>,
    IRequestHandler<PublishArticleDraft, ArticleOutcome>,
    IRequestHandler<GetArticleOperation, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleStatus, ArticleOutcome>,
    IRequestHandler<DiscoverOwnedArticles, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleDetails, ArticleOutcome>,
    IRequestHandler<CreateOwnedArticleRevision, ArticleOutcome>,
    IRequestHandler<PreviewOwnedArticlePublication, ArticleOutcome>,
    IRequestHandler<PublishOwnedArticleRevision, ArticleOutcome>,
    IRequestHandler<ListAllowedArticleTags, ArticleOutcome>,
    IRequestHandler<GetOwnedArticleAssets, ArticleOutcome>,
    IRequestHandler<GetAdministrativeSeoReport, ArticleOutcome>
{
    public Task<ArticleOutcome> Handle(GetArticleIntegrationHealth q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { client_id = q.ClientId, scopes = q.Scopes }));
    public Task<ArticleOutcome> Handle(CreateArticleDraft q, CancellationToken ct) =>
        Task.FromResult(new ArticleOutcome(201, new { client_id = q.ClientId, draft_key = q.Key }));
    public Task<ArticleOutcome> Handle(PublishArticleDraft q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-publish-dispatched", client_id = q.ClientId }));
    public Task<ArticleOutcome> Handle(GetOwnedArticleStatus q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-owned-article-dispatched", client_id = q.ClientId, id = q.BlogId }));
    public Task<ArticleOutcome> Handle(DiscoverOwnedArticles q, CancellationToken ct)
    {
        if (q.Query == "fixture-revoke")
            config[$"ContentIntegration:ExtendedMcpReadClients:{q.ClientId}"] = null;
        return Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-discovery-dispatched", client_id = q.ClientId, query = q.Query }));
    }
    public Task<ArticleOutcome> Handle(GetOwnedArticleDetails q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-details-dispatched", client_id = q.ClientId,
            content = q.BlogId == int.MaxValue ? new string('x', 410000) : "fixture" }));
    public Task<ArticleOutcome> Handle(CreateOwnedArticleRevision q, CancellationToken ct) =>
        Task.FromResult(new ArticleOutcome(201, new { marker = q.Assets is null ? "fake-revision-dispatched" : "fake-asset-write", client_id = q.ClientId }));
    public Task<ArticleOutcome> Handle(PreviewOwnedArticlePublication q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-lifecycle-preview", client_id = q.ClientId }));
    public Task<ArticleOutcome> Handle(PublishOwnedArticleRevision q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-lifecycle-publish", client_id = q.ClientId }));
    public Task<ArticleOutcome> Handle(ListAllowedArticleTags q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { client_id = q.ClientId }));
    public Task<ArticleOutcome> Handle(GetOwnedArticleAssets q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-asset-read", client_id = q.ClientId }));
    public Task<ArticleOutcome> Handle(GetAdministrativeSeoReport q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Ok(new { marker = "fake-admin-report", client_id = q.ClientId, kind = q.Kind.ToString() }));
    public Task<ArticleOutcome> Handle(GetArticleOperation q, CancellationToken ct) =>
        Task.FromResult(ArticleOutcome.Error(404, "not_found"));
}
