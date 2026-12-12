using Api.AgentInterface;
using Api.Security;
using Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;
using Npgsql;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using OpenIddict.Abstractions;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Application.Tests;

public sealed class CustomerOAuthTests
{
    private const string Resource = "https://localhost/mcp/customer";
    private const string WorkloadResource = "https://localhost/mcp/service";
    private const string Redirect = "https://client.example.test/callback";
    private const string Scope = "customer.profile.read";
    private const string Key = "synthetic-customer-oauth-hmac-key-long-enough-for-hmac-sha512-and-test-only";

    [Fact]
    public void Descriptor_is_public_pkce_and_has_no_service_or_write_permissions()
    {
        var descriptor = CustomerOAuth.CreateDescriptor("customer-client-fixture", Redirect, [Scope], Resource);
        Assert.Equal(ClientTypes.Public, descriptor.ClientType);
        Assert.Null(descriptor.ClientSecret);
        Assert.Contains(Requirements.Features.ProofKeyForCodeExchange, descriptor.Requirements);
        Assert.Contains(Permissions.GrantTypes.AuthorizationCode, descriptor.Permissions);
        Assert.DoesNotContain(Permissions.GrantTypes.ClientCredentials, descriptor.Permissions);
        Assert.Throws<InvalidOperationException>(() => CustomerOAuth.CreateDescriptor("workload-client", Redirect, [Scope], Resource));
        Assert.Throws<InvalidOperationException>(() => CustomerOAuth.CreateDescriptor("customer-client-fixture", Redirect, ["articles.publish"], Resource));
        Assert.Throws<InvalidOperationException>(() => CustomerOAuth.CreateDescriptor("customer-client-fixture", "http://example.test/callback", [Scope], Resource));
        Assert.Throws<InvalidOperationException>(() => ServiceClientProvisioning.CreateDescriptor("customer-client-fixture", new string('a', 43), [ServiceIdentityPolicies.ReadScope]));
    }

    [ServiceIdentityPostgresFact]
    public async Task Actual_code_exchange_customer_consent_and_revocation_are_bound_to_actor_client_and_resource()
    {
        var connection = Environment.GetEnvironmentVariable("T05_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("service_identity_ci", parsed.Database);
        var suffix = Guid.NewGuid().ToString("N");
        var clientId = "customer-client-" + suffix;
        var otherClient = "customer-client-other-" + suffix;
        var machine = "machine-" + suffix;
        var machineSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        // Unique numeric synthetic subjects in this disposable shared identity store.
        var userId = RandomNumberGenerator.GetInt32(100000, int.MaxValue - 10);
        var otherId = userId + 1;
        var staffId = userId + 2;
        var disabledId = userId + 3;
        var users = DispatchProxy.Create<IUserRepository, UsersProxy>();
        var proxy = (UsersProxy)(object)users;
        User Make(int id, int role, bool active)
        {
            var user = User.Create("fixture", id + "@example.test", "09000000008", "");
            typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(user, id);
            user.SetRole(new Role { Id = role, RoleName = "fixture" }, id);
            user.SetActive(active, id);
            return user;
        }
        proxy.Rows[userId] = Make(userId, 6, true);
        proxy.Rows[otherId] = Make(otherId, 6, true);
        proxy.Rows[staffId] = Make(staffId, 2, true);
        proxy.Rows[disabledId] = Make(disabledId, 6, false);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceIdentity:Enabled"] = "true",
            ["ServiceIdentity:Issuer"] = "https://localhost/api/service-identity/",
            ["ConnectionStrings:ServiceIdentity"] = connection,
            ["ContentIntegration:Enabled"] = "true",
            ["AgentInterface:ServiceEnabled"] = "true",
            ["AgentInterface:CustomerEnabled"] = "true",
            ["CustomerOAuth:ConsentOrigin"] = "https://store.example.test/",
            [$"CustomerOAuth:Clients:{clientId}"] = "true",
            [$"CustomerOAuth:Clients:{otherClient}"] = "true",
            [$"ServiceIdentity:WorkloadMcpClients:{machine}"] = "true",
            ["Jwt:Key"] = Key, ["Jwt:Issuer"] = "human-test", ["Jwt:Audience"] = "human-test"
        });
        builder.Services.AddSingleton(users);
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
                ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.Zero,
                ValidIssuer = "human-test", ValidAudience = "human-test",
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key))
            };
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
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await applications.CreateAsync(CustomerOAuth.CreateDescriptor(clientId, Redirect, [Scope], Resource));
            await applications.CreateAsync(CustomerOAuth.CreateDescriptor(otherClient, Redirect, [Scope], Resource));
            await applications.CreateAsync(ServiceClientProvisioning.CreateDescriptor(machine, machineSecret, [ServiceIdentityPolicies.ReadScope], WorkloadResource));
        }
        using var http = app.GetTestClient();
        http.BaseAddress = new Uri("https://localhost/");
        var jwt = new JwtService(builder.Configuration);
        string Human(int id) => jwt.GenerateToken([new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, "Customer")]);
        var human = Human(userId);
        var otherHuman = Human(otherId);
        string RandomUrl() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var verifier = RandomUrl();
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        Dictionary<string, string> Fields(string? resource = Resource, string method = "S256", string? scope = Scope, string? redirect = Redirect, string? client = null) =>
            new()
            {
                ["client_id"] = client ?? clientId, ["redirect_uri"] = redirect!, ["response_type"] = "code",
                ["response_mode"] = "query", ["scope"] = scope!, ["state"] = RandomUrl(),
                ["code_challenge"] = challenge, ["code_challenge_method"] = method, ["resource"] = resource!
            };
        async Task<HttpResponseMessage> Approve(Dictionary<string, string> fields, string? bearer, string decision = "approve")
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, CustomerOAuth.AuthorizePath);
            request.Content = new FormUrlEncodedContent(fields.Concat(new[] { new KeyValuePair<string,string>("decision", decision) }));
            if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            return await http.SendAsync(request);
        }
        async Task<HttpResponseMessage> Exchange(string code, string proof, string resource = Resource, string? client = null)
        {
            return await http.PostAsync(ServiceIdentityHosting.TokenPath, new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = client ?? clientId, ["code"] = code,
                ["code_verifier"] = proof, ["redirect_uri"] = Redirect, ["resource"] = resource
            }));
        }
        async Task<HttpResponseMessage> Raw(string path, string? token, string method = "tools/list")
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path);
            req.Headers.Accept.ParseAdd("application/json, text/event-stream");
            req.Headers.Add("MCP-Protocol-Version", "2025-11-25");
            if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\"}", Encoding.UTF8, "application/json");
            return await http.SendAsync(req);
        }
        async Task<HttpResponseMessage> HumanRequest(HttpMethod method, string path, string token)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await http.SendAsync(req);
        }
        static string? QueryValue(HttpResponseMessage response, string name) =>
            response.Headers.Location == null ? null :
                Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(response.Headers.Location.Query).TryGetValue(name, out var value) ? value.ToString() : null;
        async Task<string> Code()
        {
            var fields = Fields();
            using var consent = await Approve(fields, human);
            Assert.Equal(HttpStatusCode.Redirect, consent.StatusCode);
            Assert.Equal(fields["state"], QueryValue(consent, "state"));
            Assert.Equal(Redirect, consent.Headers.Location!.GetLeftPart(UriPartial.Path));
            return Assert.IsType<string>(QueryValue(consent, "code"));
        }
        async Task<string> Token(string code)
        {
            using var response = await Exchange(code, verifier);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(json.RootElement.TryGetProperty("refresh_token", out _));
            return json.RootElement.GetProperty("access_token").GetString()!;
        }

        using var metadata = await http.GetAsync(CustomerOAuth.MetadataPath);
        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        Assert.Contains(Resource, await metadata.Content.ReadAsStringAsync());
        using var anonymous = await Raw(CustomerOAuth.McpPath, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Contains(CustomerOAuth.MetadataPath, string.Join(",", anonymous.Headers.WwwAuthenticate));
        using var humanDenied = await Raw(CustomerOAuth.McpPath, human);
        Assert.False(humanDenied.IsSuccessStatusCode);
        var startFields = Fields();
        using var begin = await http.GetAsync(Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(CustomerOAuth.AuthorizePath, startFields!));
        Assert.Equal(HttpStatusCode.Redirect, begin.StatusCode);
        Assert.Equal("https://store.example.test/auth/agent-consent", begin.Headers.Location!.GetLeftPart(UriPartial.Path));
        Assert.Null(QueryValue(begin, "code"));
        Assert.Equal(startFields["state"], QueryValue(begin, "state"));
        // A request rejected by our local state bounds must write the actual 400
        // result, not silently return 200 from a discarded IResult.
        var shortState = Fields();
        shortState["state"] = "short";
        using var rejectedBegin = await http.GetAsync(Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(CustomerOAuth.AuthorizePath, shortState!));
        Assert.Equal(HttpStatusCode.BadRequest, rejectedBegin.StatusCode);
        Assert.Null(rejectedBegin.Headers.Location);
        Assert.Contains("invalid_request", await rejectedBegin.Content.ReadAsStringAsync());
        using var noHuman = await Approve(Fields(), null);
        Assert.Null(QueryValue(noHuman, "code"));
        foreach (var actor in new[] { Human(staffId), Human(disabledId) })
        {
            using var denied = await Approve(Fields(), actor);
            Assert.Null(QueryValue(denied, "code"));
        }
        using var deniedByOwner = await Approve(Fields(), human, "deny");
        Assert.Equal("access_denied", QueryValue(deniedByOwner, "error"));
        foreach (var invalid in new[] { Fields(method: "plain"), Fields(resource: WorkloadResource), Fields(scope: "articles.publish"),
            Fields(redirect: "https://attacker.example.test/callback"), Fields(client: machine) })
        {
            using var denied = await Approve(invalid, human);
            Assert.Null(QueryValue(denied, "code"));
            Assert.NotEqual("attacker.example.test", denied.Headers.Location?.Host);
        }
        var missingProof = Fields();
        missingProof.Remove("code_challenge");
        missingProof.Remove("code_challenge_method");
        using var deniedPkce = await Approve(missingProof, human);
        Assert.Null(QueryValue(deniedPkce, "code"));
        using var badProof = await Exchange(await Code(), RandomUrl());
        Assert.False(badProof.IsSuccessStatusCode);
        using var wrongResource = await Exchange(await Code(), verifier, WorkloadResource);
        Assert.False(wrongResource.IsSuccessStatusCode);
        using var wrongClient = await Exchange(await Code(), verifier, client: otherClient);
        Assert.False(wrongClient.IsSuccessStatusCode);

        using var machineResponse = await http.PostAsync(ServiceIdentityHosting.TokenPath, new FormUrlEncodedContent(new Dictionary<string,string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = machine, ["client_secret"] = machineSecret,
            ["scope"] = ServiceIdentityPolicies.ReadScope, ["resource"] = WorkloadResource
        }));
        Assert.Equal(HttpStatusCode.OK, machineResponse.StatusCode);
        using var machineJson = JsonDocument.Parse(await machineResponse.Content.ReadAsStringAsync());
        var machineToken = machineJson.RootElement.GetProperty("access_token").GetString()!;
        using var machineDenied = await Raw(CustomerOAuth.McpPath, machineToken);
        Assert.False(machineDenied.IsSuccessStatusCode);

        var code = await Code();
        var token = await Token(code);
        using var workloadDenied = await Raw("/mcp/service", token);
        Assert.False(workloadDenied.IsSuccessStatusCode);
        using var humanRouteDenied = await HumanRequest(HttpMethod.Get, "/api/customer-oauth/grants", token);
        Assert.False(humanRouteDenied.IsSuccessStatusCode);
        using var delegatedHttp = app.GetTestClient();
        delegatedHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await using var mcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "customer-test" }, delegatedHttp));
        Assert.Equal("customer_health", Assert.Single(await mcp.ListToolsAsync()).Name);
        var health = await mcp.CallToolAsync("customer_health", new Dictionary<string, object?>());
        Assert.NotEqual(true, health.IsError);
        Assert.Contains(Scope, JsonSerializer.Serialize(health));
        Assert.DoesNotContain(userId.ToString(), JsonSerializer.Serialize(health));

        // Current shop identity, not token role, is authoritative on each request.
        proxy.Rows[userId].SetActive(false, userId);
        using var inactiveDenied = await Raw(CustomerOAuth.McpPath, token);
        Assert.False(inactiveDenied.IsSuccessStatusCode);
        proxy.Rows[userId].SetActive(true, userId);
        var unusedCode = await Code();
        using var grantsResponse = await HumanRequest(HttpMethod.Get, "/api/customer-oauth/grants", human);
        Assert.Equal(HttpStatusCode.OK, grantsResponse.StatusCode);
        using var grantsJson = JsonDocument.Parse(await grantsResponse.Content.ReadAsStringAsync());
        var grantIds = grantsJson.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetString()!).ToArray();
        Assert.NotEmpty(grantIds);
        foreach (var id in grantIds)
        {
            var url = "/api/customer-oauth/grants/" + id + "/revoke";
            using var foreign = await HumanRequest(HttpMethod.Post, url, otherHuman);
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
            using var revoke = await HumanRequest(HttpMethod.Post, url, human);
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }
        using var revoked = await Raw(CustomerOAuth.McpPath, token);
        Assert.False(revoked.IsSuccessStatusCode);
        using var unusedRevoked = await Exchange(unusedCode, verifier);
        Assert.False(unusedRevoked.IsSuccessStatusCode);
        using var replay = await Exchange(code, verifier);
        Assert.False(replay.IsSuccessStatusCode);

        // Independent grant and live operator marker; permission removal denies old bearer.
        var prior = await Token(await Code());
        using var revokeAll = await HumanRequest(HttpMethod.Post, "/api/customer-oauth/grants/revoke-all", human);
        Assert.Equal(HttpStatusCode.NoContent, revokeAll.StatusCode);
        using var allRevoked = await Raw(CustomerOAuth.McpPath, prior);
        Assert.False(allRevoked.IsSuccessStatusCode);
        var fresh = await Token(await Code());
        app.Configuration[$"CustomerOAuth:Clients:{clientId}"] = "false";
        using var removed = await Raw(CustomerOAuth.McpPath, fresh);
        Assert.False(removed.IsSuccessStatusCode);
    }

    public class UsersProxy : DispatchProxy
    {
        public Dictionary<int, User> Rows { get; } = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IUserRepository.GetByIdAsync)
                ? Task.FromResult(Rows.GetValueOrDefault((int)args![0]!))
                : throw new NotSupportedException(method?.Name);
    }
}
