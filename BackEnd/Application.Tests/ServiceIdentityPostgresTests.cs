using Api.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OpenIddict.Abstractions;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Application.Tests;

/// <summary>Requires an explicitly opted-in, migrated disposable loopback PostgreSQL database.</summary>
public sealed class ServiceIdentityPostgresFactAttribute : FactAttribute
{
    public ServiceIdentityPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("T05_TEST_CONNECTION")))
            Skip = "T05_TEST_CONNECTION not supplied; disposable PostgreSQL integration test not run.";
    }
}

public sealed class ServiceIdentityPostgresTests
{
    [ServiceIdentityPostgresFact]
    public async Task Token_exchange_enforces_client_scopes_and_isolation_and_revocation()
    {
        var connection = Environment.GetEnvironmentVariable("T05_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        // Never run against a shop database. This gate intentionally accepts only a disposable local target.
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("service_identity_ci", parsed.Database);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceIdentity:Enabled"] = "true",
            ["ServiceIdentity:Issuer"] = "https://localhost/api/service-identity/",
            ["ConnectionStrings:ServiceIdentity"] = connection
        });
        // A separate human JWT scheme matches the relevant legacy security boundary.
        var humanKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64));
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = "legacy-test",
                ValidateAudience = true, ValidAudience = "legacy-test",
                ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
                ValidateIssuerSigningKey = true, IssuerSigningKey = humanKey
            };
        });
        Assert.True(builder.Services.AddServiceIdentity(builder.Configuration, builder.Environment));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapServiceIdentityEndpoints();
        app.MapGet("/legacy-admin", () => "legacy").RequireAuthorization(new AuthorizeAttribute { Roles = "Admin" });
        app.MapGet("/draft-probe", () => "draft-scope").RequireAuthorization(ServiceIdentityPolicies.DraftPolicy);
        app.MapGet("/publish-probe", () => "publish-scope").RequireAuthorization(ServiceIdentityPolicies.PublishPolicy);
        await app.StartAsync();

        using var http = app.GetTestClient();
        http.BaseAddress = new Uri("https://localhost/");
        var clientId = "studio-ci-" + Guid.NewGuid().ToString("N");
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await manager.CreateAsync(ServiceClientProvisioning.CreateDescriptor(
                clientId, secret, [ServiceIdentityPolicies.ReadScope]));
        }

        async Task<HttpResponseMessage> Exchange(string id, string credential, string? scope)
        {
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = id,
                ["client_secret"] = credential
            };
            if (scope is not null) form["scope"] = scope;
            using var content = new FormUrlEncodedContent(form);
            return await http.PostAsync(ServiceIdentityHosting.TokenPath, content);
        }

        async Task<HttpResponseMessage> Get(string path, string? token = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await http.SendAsync(request);
        }

        using var good = await Exchange(clientId, secret, ServiceIdentityPolicies.ReadScope);
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        using var json = JsonDocument.Parse(await good.Content.ReadAsStringAsync());
        var token = json.RootElement.GetProperty("access_token").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.False(json.RootElement.TryGetProperty("refresh_token", out _));
        Assert.InRange(json.RootElement.GetProperty("expires_in").GetInt64(), 1L, 300L);

        using var me = await Get(ServiceIdentityHosting.ProbePath, token);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using var meJson = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.Equal(clientId, meJson.RootElement.GetProperty("client_id").GetString());
        Assert.Equal(ServiceIdentityPolicies.Audience, meJson.RootElement.GetProperty("audience").GetString());

        using var wrong = await Exchange(clientId, "not-the-secret", ServiceIdentityPolicies.ReadScope);
        Assert.False(wrong.IsSuccessStatusCode);
        using var missing = await Exchange("unknown-client", secret, ServiceIdentityPolicies.ReadScope);
        Assert.False(missing.IsSuccessStatusCode);
        using var ungranted = await Exchange(clientId, secret, ServiceIdentityPolicies.DraftScope);
        Assert.False(ungranted.IsSuccessStatusCode);
        using var deniedPublishGrant = await Exchange(clientId, secret, ServiceIdentityPolicies.PublishScope);
        Assert.False(deniedPublishGrant.IsSuccessStatusCode);
        using var unknown = await Exchange(clientId, secret, "articles.delete");
        Assert.False(unknown.IsSuccessStatusCode);
        using var omitted = await Exchange(clientId, secret, null);
        Assert.False(omitted.IsSuccessStatusCode);
        using var noToken = await Get(ServiceIdentityHosting.ProbePath);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        using var forbiddenDraft = await Get("/draft-probe", token);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenDraft.StatusCode);
        using var forbiddenPublish = await Get("/publish-probe", token);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPublish.StatusCode);
        using var forbiddenLegacy = await Get("/legacy-admin", token);
        Assert.Equal(HttpStatusCode.Unauthorized, forbiddenLegacy.StatusCode);

        var human = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            "legacy-test", "legacy-test", [new Claim(ClaimTypes.Role, "Admin")],
            expires: DateTime.UtcNow.AddMinutes(2),
            signingCredentials: new SigningCredentials(humanKey, SecurityAlgorithms.HmacSha256)));
        using var humanLegacy = await Get("/legacy-admin", human);
        Assert.Equal(HttpStatusCode.OK, humanLegacy.StatusCode);
        using var humanService = await Get(ServiceIdentityHosting.ProbePath, human);
        Assert.Equal(HttpStatusCode.Unauthorized, humanService.StatusCode);
        using var tampered = await Get(ServiceIdentityHosting.ProbePath, "x" + token);
        Assert.Equal(HttpStatusCode.Unauthorized, tampered.StatusCode);

        // Update/revoke through the real manager, checking existing-token validation.
        var newSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            var existing = (await manager.FindByClientIdAsync(clientId))!;
            await manager.UpdateAsync(existing, newSecret);
            await tokens.RevokeByApplicationIdAsync((await manager.GetIdAsync(existing))!);
        }
        using var oldSecret = await Exchange(clientId, secret, ServiceIdentityPolicies.ReadScope);
        Assert.False(oldSecret.IsSuccessStatusCode);
        using var oldToken = await Get(ServiceIdentityHosting.ProbePath, token);
        Assert.Equal(HttpStatusCode.Unauthorized, oldToken.StatusCode);
        using var rotated = await Exchange(clientId, newSecret, ServiceIdentityPolicies.ReadScope);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        using var rotatedJson = JsonDocument.Parse(await rotated.Content.ReadAsStringAsync());
        var rotatedToken = rotatedJson.RootElement.GetProperty("access_token").GetString()!;

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceIdentity:Provision:ClientId"] = clientId
            }).Build();
            await ServiceClientProvisioning.RunAsync("revoke", config, manager, tokens,
                scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("T05Test"));
        }
        using var revoked = await Exchange(clientId, newSecret, ServiceIdentityPolicies.ReadScope);
        Assert.False(revoked.IsSuccessStatusCode);
        using var revokedToken = await Get(ServiceIdentityHosting.ProbePath, rotatedToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedToken.StatusCode);
        await app.StopAsync();
    }
}
