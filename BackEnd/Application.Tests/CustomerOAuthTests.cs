using Api.AgentInterface;
using Api.Security;
using Application.Capabilities.Customer;
using MediatR;
using Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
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
        var payments = CustomerOAuth.CreateDescriptor("customer-client-fixture", Redirect,
            ["customer.payments.read", "customer.checkout.prepare"], Resource);
        Assert.Contains(Permissions.Prefixes.Scope + "customer.payments.read", payments.Permissions);
        Assert.Contains(Permissions.Prefixes.Scope + "customer.checkout.prepare", payments.Permissions);
    }

    [Fact]
    public void Checkout_ticket_is_protected_expiring_and_owner_bound()
    {
        var protector = new EphemeralDataProtectionProvider();
        var ticket = new CheckoutTicket(42, new CheckoutSelection(new string('a', 64), 1, 2, 3, "private-coupon"),
            new string('b', 64), DateTimeOffset.UtcNow.AddMinutes(4));
        var token = CustomerCheckoutHandoff.Protect(protector, ticket);
        Assert.DoesNotContain("private-coupon", token);
        Assert.Equal(ticket, CustomerCheckoutHandoff.Read(protector, token, 42));
        Assert.Null(CustomerCheckoutHandoff.Read(protector, token, 43));
        Assert.Null(CustomerCheckoutHandoff.Read(protector, token + "a", 42));
        Assert.Null(CustomerCheckoutHandoff.Read(protector,
            CustomerCheckoutHandoff.Protect(protector, ticket with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) }), 42));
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
        var probe = new CustomerWireProbe();
        builder.Services.AddSingleton(probe);
        // Each test host owns its fake handlers; do not discover unrelated fixtures.
        builder.Services.AddMediatR(o =>
        {
            o.TypeEvaluator = type => type == typeof(CustomerWireHandlers);
            o.RegisterServicesFromAssemblyContaining<CustomerOAuthTests>();
        });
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
            await applications.CreateAsync(CustomerOAuth.CreateDescriptor(otherClient, Redirect, [Scope, "customer.addresses.read", "customer.orders.read", "customer.cart.read", "customer.cart.write", "customer.payments.read", "customer.checkout.prepare"], Resource));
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
        async Task<HttpResponseMessage> Raw(string path, string? token, string method = "tools/list", string args = "")
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path);
            req.Headers.Accept.ParseAdd("application/json, text/event-stream");
            req.Headers.Add("MCP-Protocol-Version", "2025-11-25");
            if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\"" + args + "}", Encoding.UTF8, "application/json");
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
        async Task<string> Code(string? client = null, string scopes = Scope, string? bearer = null)
        {
            var fields = Fields(scope: scopes, client: client);
            using var consent = await Approve(fields, bearer ?? human);
            Assert.Equal(HttpStatusCode.Redirect, consent.StatusCode);
            Assert.Equal(fields["state"], QueryValue(consent, "state"));
            Assert.Equal(Redirect, consent.Headers.Location!.GetLeftPart(UriPartial.Path));
            return Assert.IsType<string>(QueryValue(consent, "code"));
        }
        async Task<string> Token(string code, string? client = null)
        {
            using var response = await Exchange(code, verifier, client: client);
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
        var profileTools = await mcp.ListToolsAsync();
        Assert.Equal(new[] { "customer_health", "get_my_profile" }, profileTools.Select(x => x.Name).Order().ToArray());
        var profile = await mcp.CallToolAsync("get_my_profile", new Dictionary<string, object?>());
        Assert.NotEqual(true, profile.IsError);
        Assert.Equal("wire-" + userId, profile.StructuredContent!.Value.GetProperty("data").GetProperty("fullName").GetString());
        Assert.Equal(userId, probe.LastCustomerId);
        Assert.Equal(1, probe.Calls);
        using var noAddressScope = await Raw(CustomerOAuth.McpPath, token, "tools/call",
            ",\"params\":{\"name\":\"get_my_address\",\"arguments\":{\"request\":{\"address_id\":1}}}");
        Assert.DoesNotContain("wire-address", await noAddressScope.Content.ReadAsStringAsync());
        using var noOrderScope = await Raw(CustomerOAuth.McpPath, token, "tools/call",
            ",\"params\":{\"name\":\"list_my_orders\",\"arguments\":{}}");
        Assert.DoesNotContain("wire-order", await noOrderScope.Content.ReadAsStringAsync());
        Assert.Equal(1, probe.Calls);
        var health = await mcp.CallToolAsync("customer_health", new Dictionary<string, object?>());
        Assert.NotEqual(true, health.IsError);
        Assert.Contains(Scope, JsonSerializer.Serialize(health));
        Assert.DoesNotContain(userId.ToString(), JsonSerializer.Serialize(health));
        // A distinct customer grants all implemented read scopes to another registered client.
        var allScopes = Scope + " customer.addresses.read customer.orders.read";
        var secondToken = await Token(await Code(otherClient, allScopes, otherHuman), otherClient);
        using var secondHttp = app.GetTestClient();
        secondHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
        await using var secondMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "customer-all-reads" }, secondHttp));
        var allTools = await secondMcp.ListToolsAsync();
        Assert.Equal(new[] { "customer_health", "get_my_address", "get_my_order", "get_my_order_status",
            "get_my_profile", "list_my_addresses", "list_my_orders" }, allTools.Select(x => x.Name).Order().ToArray());
        Assert.All(allTools, tool => Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint == true));
        foreach (var tool in allTools)
        {
            var schema = tool.ProtocolTool.InputSchema.GetRawText();
            Assert.DoesNotContain("customerId", schema);
            Assert.DoesNotContain("customer_id", schema);
            Assert.DoesNotContain("userId", schema);
            Assert.DoesNotContain("user_id", schema);
        }
        var secondProfile = await secondMcp.CallToolAsync("get_my_profile", new Dictionary<string, object?>());
        Assert.Equal("wire-" + otherId, secondProfile.StructuredContent!.Value.GetProperty("data").GetProperty("fullName").GetString());
        foreach (var name in new[] { "list_my_addresses", "list_my_orders", "get_my_address", "get_my_order", "get_my_order_status" })
        {
            var arguments = new Dictionary<string, object?>();
            if (name == "get_my_address") arguments["request"] = new { address_id = 1 };
            else if (name.StartsWith("get_my_order")) arguments["request"] = new { order_id = 1 };
            var result = await secondMcp.CallToolAsync(name, arguments);
            Assert.NotEqual(true, result.IsError);
            Assert.Equal(otherId, probe.LastCustomerId);
        }
        var calls = probe.Calls;
        using var injectedActor = await Raw(CustomerOAuth.McpPath, secondToken, "tools/call",
            ",\"params\":{\"name\":\"get_my_order\",\"arguments\":{\"request\":{\"order_id\":1,\"customer_id\":" + userId + "}}}");
        Assert.DoesNotContain("wire-order", await injectedActor.Content.ReadAsStringAsync());
        Assert.Equal(calls, probe.Calls);
        using var otherService = await Raw("/mcp/service", secondToken);
        Assert.False(otherService.IsSuccessStatusCode);
        // Shopping discovery is scope-specific. Write is never inherited from read.
        var cartReadToken = await Token(await Code(otherClient, "customer.cart.read", otherHuman), otherClient);
        using var cartReadHttp = app.GetTestClient();
        cartReadHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cartReadToken);
        await using var cartReadMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "cart-read" }, cartReadHttp));
        Assert.Equal(new[] { "customer_health", "get_my_cart", "preview_cart_total", "validate_cart", "validate_discount_code" },
            (await cartReadMcp.ListToolsAsync()).Select(x => x.Name).Order().ToArray());
        var cartRead = await cartReadMcp.CallToolAsync("get_my_cart", new Dictionary<string, object?>());
        Assert.NotEqual(true, cartRead.IsError);
        var revision = cartRead.StructuredContent!.Value.GetProperty("data").GetProperty("revision").GetString()!;
        Assert.Equal(CustomerWireHandlers.CartRevision(otherId), revision);
        var beforeDenied = probe.Changes;
        string CallArgs(string name, object body) => ",\"params\":" + JsonSerializer.Serialize(new { name, arguments = new { request = body } });
        using var readCannotWrite = await Raw(CustomerOAuth.McpPath, cartReadToken, "tools/call",
            CallArgs("add_cart_item", new { expected_revision = revision, offer_id = 1, quantity = 2 }));
        Assert.Equal(beforeDenied, probe.Changes);
        var writeOnlyToken = await Token(await Code(otherClient, "customer.cart.write", otherHuman), otherClient);
        using var writeOnlyHttp = app.GetTestClient();
        writeOnlyHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", writeOnlyToken);
        await using var writeOnlyMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "cart-write-only" }, writeOnlyHttp));
        Assert.Equal("customer_health", Assert.Single(await writeOnlyMcp.ListToolsAsync()).Name);
        var cartWriteToken = await Token(await Code(otherClient, "customer.cart.read customer.cart.write", otherHuman), otherClient);
        using var cartWriteHttp = app.GetTestClient();
        cartWriteHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cartWriteToken);
        await using var cartWriteMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "cart-write" }, cartWriteHttp));
        var cartTools = await cartWriteMcp.ListToolsAsync();
        Assert.Equal(new[] { "add_cart_item", "clear_my_cart", "customer_health", "get_my_cart", "preview_cart_total",
            "remove_cart_item", "update_cart_item", "validate_cart", "validate_discount_code" }, cartTools.Select(x => x.Name).Order().ToArray());
        Assert.False(cartTools.Single(x => x.Name == "add_cart_item").ProtocolTool.Annotations?.ReadOnlyHint == true);
        Assert.True(cartTools.Single(x => x.Name == "clear_my_cart").ProtocolTool.Annotations?.ReadOnlyHint == true);
        foreach (var tool in cartTools)
        {
            var schema = tool.ProtocolTool.InputSchema.GetRawText();
            Assert.DoesNotContain("customerId", schema);
            Assert.DoesNotContain("customer_id", schema);
            Assert.DoesNotContain("userId", schema);
            Assert.DoesNotContain("user_id", schema);
        }
        foreach (var name in new[] { "validate_cart", "preview_cart_total", "validate_discount_code" })
        {
            var args = new Dictionary<string, object?>();
            if (name == "validate_discount_code") args["request"] = new { code = "FIXTURE" };
            var read = await cartWriteMcp.CallToolAsync(name, args);
            Assert.NotEqual(true, read.IsError);
            Assert.Equal(otherId, probe.LastCustomerId);
        }
        foreach (var name in new[] { "add_cart_item", "update_cart_item", "remove_cart_item" })
        {
            object body = name switch
            {
                "add_cart_item" => new { expected_revision = revision, offer_id = 1, quantity = 2 },
                "update_cart_item" => new { expected_revision = revision, item_id = 1, quantity = 3 },
                _ => new { expected_revision = revision, item_id = 1 }
            };
            var result = await cartWriteMcp.CallToolAsync(name, new Dictionary<string, object?> { ["request"] = body });
            Assert.NotEqual(true, result.IsError);
            Assert.Equal(otherId, probe.LastCustomerId);
        }
        Assert.Equal(beforeDenied + 3, probe.Changes);
        using var injectedCartActor = await Raw(CustomerOAuth.McpPath, cartWriteToken, "tools/call",
            CallArgs("update_cart_item", new { expected_revision = revision, item_id = 1, quantity = 3, customer_id = userId }));
        Assert.Equal(beforeDenied + 3, probe.Changes);
        var clearLink = await cartWriteMcp.CallToolAsync("clear_my_cart", new Dictionary<string, object?> { ["request"] = new { expected_revision = revision } });
        Assert.NotEqual(true, clearLink.IsError);
        Assert.Equal("https://store.example.test/auth/agent-consent?cart_clear=" + revision,
            clearLink.StructuredContent!.Value.GetProperty("data").GetProperty("confirmationUrl").GetString());
        Assert.True(clearLink.StructuredContent.Value.GetProperty("data").GetProperty("requiresHumanConfirmation").GetBoolean());
        Assert.Equal(beforeDenied + 3, probe.Changes);
        using var foreignPreview = await HumanRequest(HttpMethod.Get, "/api/customer-oauth/cart/clear-preview?revision=" + revision, human);
        Assert.Equal(HttpStatusCode.Conflict, foreignPreview.StatusCode);
        using var ownPreview = await HumanRequest(HttpMethod.Get, "/api/customer-oauth/cart/clear-preview?revision=" + revision, otherHuman);
        Assert.Equal(HttpStatusCode.OK, ownPreview.StatusCode);
        async Task<HttpResponseMessage> ConfirmClear(string bearer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/customer-oauth/cart/clear");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["revision"] = revision });
            return await http.SendAsync(request);
        }
        using var delegatedClear = await ConfirmClear(cartWriteToken);
        Assert.False(delegatedClear.IsSuccessStatusCode);
        using var foreignClear = await ConfirmClear(human);
        Assert.Equal(HttpStatusCode.Conflict, foreignClear.StatusCode);
        Assert.Equal(beforeDenied + 3, probe.Changes);
        using var confirmedClear = await ConfirmClear(otherHuman);
        Assert.Equal(HttpStatusCode.OK, confirmedClear.StatusCode);
        Assert.Equal(CartChange.Clear, probe.LastChange);
        Assert.Equal(otherId, probe.LastCustomerId);
        Assert.Equal(beforeDenied + 4, probe.Changes);
        // Payment scopes are separate; an older cart or order grant does not acquire them.
        var paymentOnlyToken = await Token(await Code(otherClient, "customer.payments.read customer.checkout.prepare", otherHuman), otherClient);
        using var paymentOnlyHttp = app.GetTestClient();
        paymentOnlyHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", paymentOnlyToken);
        await using var paymentOnlyMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "payment-only" }, paymentOnlyHttp));
        Assert.Equal("customer_health", Assert.Single(await paymentOnlyMcp.ListToolsAsync()).Name);
        var paymentScopes = "customer.orders.read customer.addresses.read customer.cart.read customer.payments.read customer.checkout.prepare";
        var paymentToken = await Token(await Code(otherClient, paymentScopes, otherHuman), otherClient);
        using var paymentHttp = app.GetTestClient();
        paymentHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", paymentToken);
        await using var paymentMcp = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(Resource), Name = "payment-handoff" }, paymentHttp));
        var paymentTools = await paymentMcp.ListToolsAsync();
        foreach (var name in new[] { "list_payment_methods", "get_my_payment_status", "get_my_payment_receipt", "prepare_checkout", "prepare_payment" })
            Assert.True(paymentTools.Single(t => t.Name == name).ProtocolTool.Annotations?.ReadOnlyHint == true);
        Assert.DoesNotContain(paymentTools, t => t.Name is "create_order" or "pay_order" or "verify_payment");
        var methodsResult = await paymentMcp.CallToolAsync("list_payment_methods", new Dictionary<string, object?>());
        Assert.NotEqual(true, methodsResult.IsError);
        var argsForOrder = new Dictionary<string, object?> { ["request"] = new { order_id = 1 } };
        Assert.NotEqual(true, (await paymentMcp.CallToolAsync("get_my_payment_status", argsForOrder)).IsError);
        var handoff = await paymentMcp.CallToolAsync("prepare_payment", argsForOrder);
        Assert.Equal("https://store.example.test/fa/order?orderId=1",
            handoff.StructuredContent!.Value.GetProperty("data").GetProperty("confirmationUrl").GetString());
        var proposalLink = await paymentMcp.CallToolAsync("prepare_checkout", new Dictionary<string, object?> {
            ["request"] = new { expected_revision = revision, address_id = 1, shipping_method_id = 2, payment_method_id = 3, discount_code = "PRIVATE" }
        });
        Assert.NotEqual(true, proposalLink.IsError);
        var proposalUrl = proposalLink.StructuredContent!.Value.GetProperty("data").GetProperty("confirmationUrl").GetString()!;
        Assert.DoesNotContain("PRIVATE", proposalUrl);
        var ticket = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(proposalUrl).Query)["checkout"].ToString();
        var previewPath = "/api/customer-oauth/checkout/preview?ticket=" + Uri.EscapeDataString(ticket);
        using var delegatedCheckout = await HumanRequest(HttpMethod.Get, previewPath, paymentToken);
        Assert.False(delegatedCheckout.IsSuccessStatusCode);
        using var foreignCheckout = await HumanRequest(HttpMethod.Get, previewPath, human);
        Assert.Equal(HttpStatusCode.Conflict, foreignCheckout.StatusCode);
        using var ownCheckout = await HumanRequest(HttpMethod.Get, previewPath, otherHuman);
        Assert.Equal(HttpStatusCode.OK, ownCheckout.StatusCode);
        Assert.Equal(beforeDenied + 4, probe.Changes);
        using var forbiddenConfirm = new HttpRequestMessage(HttpMethod.Post, "/api/customer-oauth/checkout/confirm");
        forbiddenConfirm.Headers.Authorization = new AuthenticationHeaderValue("Bearer", paymentToken);
        forbiddenConfirm.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["ticket"] = ticket });
        using var noDirectCheckout = await http.SendAsync(forbiddenConfirm);
        Assert.False(noDirectCheckout.IsSuccessStatusCode);
        // Owner revocation below must leave the other customer's independent grant valid.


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
        var beforeRevokedCall = probe.Calls;
        using var revokedCall = await Raw(CustomerOAuth.McpPath, token, "tools/call",
            ",\"params\":{\"name\":\"get_my_profile\",\"arguments\":{}}");
        Assert.False(revokedCall.IsSuccessStatusCode);
        Assert.Equal(beforeRevokedCall, probe.Calls);
        using var surviving = await Raw(CustomerOAuth.McpPath, secondToken);
        Assert.True(surviving.IsSuccessStatusCode);
        var remaining = await secondMcp.CallToolAsync("get_my_profile", new Dictionary<string, object?>());
        Assert.Equal("wire-" + otherId, remaining.StructuredContent!.Value.GetProperty("data").GetProperty("fullName").GetString());
        using var cleanOther = await HumanRequest(HttpMethod.Post, "/api/customer-oauth/grants/revoke-all", otherHuman);
        Assert.Equal(HttpStatusCode.NoContent, cleanOther.StatusCode);
        using var otherRevoked = await Raw(CustomerOAuth.McpPath, secondToken);
        Assert.False(otherRevoked.IsSuccessStatusCode);
        var writesBeforeRevoked = probe.Changes;
        using var revokedWrite = await Raw(CustomerOAuth.McpPath, cartWriteToken, "tools/call",
            CallArgs("remove_cart_item", new { expected_revision = revision, item_id = 1 }));
        Assert.False(revokedWrite.IsSuccessStatusCode);
        Assert.Equal(writesBeforeRevoked, probe.Changes);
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


// Synthetic wire handlers deliberately exercise the transport/authorization boundary;
// actual owner-filtered EF projections are covered in CommerceOwnershipTests.
public sealed class CustomerWireProbe
{
    public int Calls { get; private set; }
    public int LastCustomerId { get; private set; }
    public void Observe(int id) { Calls++; LastCustomerId = id; }
    public int Changes { get; private set; }
    public CartChange? LastChange { get; private set; }
    public void ObserveChange(CartChange change) { Changes++; LastChange = change; }
}
public sealed class CustomerWireHandlers(CustomerWireProbe probe) :
    IRequestHandler<ReadMyProfile, CustomerReadResult<CustomerProfile>>,
    IRequestHandler<ListMyAddresses, CustomerReadResult<CustomerPage<AddressSummary>>>,
    IRequestHandler<ReadMyAddress, CustomerReadResult<AddressDetails>>,
    IRequestHandler<ListMyOrders, CustomerReadResult<CustomerPage<CustomerOrderSummary>>>,
    IRequestHandler<ReadMyOrder, CustomerReadResult<CustomerOrderDetails>>,
    IRequestHandler<ReadMyOrderStatus, CustomerReadResult<CustomerOrderStatus>>,
    IRequestHandler<GetMyCart, CustomerReadResult<CustomerCartView>>,
    IRequestHandler<ValidateMyCart, CustomerReadResult<CartValidation>>,
    IRequestHandler<PreviewMyCart, CustomerReadResult<CartQuotePreview>>,
    IRequestHandler<ValidateMyCoupon, CustomerReadResult<CouponValidation>>,
    IRequestHandler<ChangeMyCart, CustomerReadResult<CartMutationReceipt>>,
    IRequestHandler<ListMyPaymentMethods, CustomerReadResult<PaymentMethodsView>>,
    IRequestHandler<ReadMyPaymentState, CustomerReadResult<CustomerPaymentState>>,
    IRequestHandler<ReadMyPaymentReceipt, CustomerReadResult<CustomerPaymentReceipt>>,
    IRequestHandler<ReviewMyCheckout, CustomerReadResult<CheckoutReview>>
{
    private Task<CustomerReadResult<T>> Return<T>(int actor, T value) where T : class
    {
        probe.Observe(actor);
        return Task.FromResult(CustomerReadResult<T>.Success(value));
    }
    private static CustomerOrderSummary Order(int id) => new(id, DateTime.UnixEpoch, "Pending", 100, 10, 0, 110);
    public Task<CustomerReadResult<CustomerProfile>> Handle(ReadMyProfile q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerProfile("wire-" + q.CustomerId, "fixture@example.test", "09000000008"));
    public Task<CustomerReadResult<CustomerPage<AddressSummary>>> Handle(ListMyAddresses q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerPage<AddressSummary>([new(1, "wire-address", "city", "state", true)], null));
    public Task<CustomerReadResult<AddressDetails>> Handle(ReadMyAddress q, CancellationToken ct) =>
        Return(q.CustomerId, new AddressDetails(q.AddressId, "wire-address", "city", "state", "123", "09000000008", "fixture", true));
    public Task<CustomerReadResult<CustomerPage<CustomerOrderSummary>>> Handle(ListMyOrders q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerPage<CustomerOrderSummary>([Order(1)], null));
    public Task<CustomerReadResult<CustomerOrderDetails>> Handle(ReadMyOrder q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerOrderDetails(Order(q.OrderId), "wire-order", new CustomerPage<CustomerOrderItem>([], null)));
    public Task<CustomerReadResult<CustomerOrderStatus>> Handle(ReadMyOrderStatus q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerOrderStatus(q.OrderId, "Pending", "wire-order"));
    public static string CartRevision(int actor) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("cart-" + actor))).ToLowerInvariant();
    public Task<CustomerReadResult<CustomerCartView>> Handle(GetMyCart q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerCartView(CartRevision(q.CustomerId), true,
            [new CartLine(1, 1, 1, "wire-cart", null, null, 2, true, true, 100m, 100m)]));
    public Task<CustomerReadResult<CartValidation>> Handle(ValidateMyCart q, CancellationToken ct) =>
        Return(q.CustomerId, new CartValidation(CartRevision(q.CustomerId), true, null));
    public Task<CustomerReadResult<CartQuotePreview>> Handle(PreviewMyCart q, CancellationToken ct) =>
        Return(q.CustomerId, new CartQuotePreview(CartRevision(q.CustomerId), 200m, 0m, 0m, 0m, false, 200m, DateTime.UnixEpoch));
    public Task<CustomerReadResult<CouponValidation>> Handle(ValidateMyCoupon q, CancellationToken ct) =>
        Return(q.CustomerId, new CouponValidation(CartRevision(q.CustomerId), false, 0));
    public Task<CustomerReadResult<PaymentMethodsView>> Handle(ListMyPaymentMethods q, CancellationToken ct) =>
        Return(q.CustomerId, new PaymentMethodsView([new(3, "wire-payment", "Kartik", true)]));
    public Task<CustomerReadResult<CustomerPaymentState>> Handle(ReadMyPaymentState q, CancellationToken ct) =>
        Return(q.CustomerId, new CustomerPaymentState(q.OrderId, "Pending", "not_started", "Kartik",
            200m, null, null, null, null, null, true, false));
    public Task<CustomerReadResult<CustomerPaymentReceipt>> Handle(ReadMyPaymentReceipt q, CancellationToken ct) =>
        Task.FromResult(CustomerReadResult<CustomerPaymentReceipt>.Fail("not_verified"));
    public Task<CustomerReadResult<CheckoutReview>> Handle(ReviewMyCheckout q, CancellationToken ct) =>
        Return(q.CustomerId, new CheckoutReview(new string('b', 64), q.Selection.Revision, "wire-address", "fixture-address",
            "wire-shipping", "wire-payment", "Kartik", new Application.Common.CheckoutQuote(200m, 10m, 0m, 210m),
            [new CheckoutReviewLine("wire-cart", null, null, 2, 100m, 200m)]));
    public Task<CustomerReadResult<CartMutationReceipt>> Handle(ChangeMyCart q, CancellationToken ct)
    {
        if (q.Revision != CartRevision(q.CustomerId))
            return Task.FromResult(CustomerReadResult<CartMutationReceipt>.Fail("cart_conflict"));
        probe.ObserveChange(q.Change);
        return Return(q.CustomerId, new CartMutationReceipt(new string('f', 64), true));
    }

}
