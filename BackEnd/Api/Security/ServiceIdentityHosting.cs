using System.Security.Claims;
using global::Application.Capabilities.Content;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OnlineShop.Infrastructure.Persistence;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Api.Security;

public static class ServiceIdentityHosting
{
    public const string TokenPath = "/api/service-identity/token";
    public const string ProbePath = "/api/service-identity/me";

    public static bool AddServiceIdentity(this IServiceCollection services,
        IConfiguration configuration, IWebHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>("ServiceIdentity:Enabled"))
        {
            if (configuration.GetValue<bool>("AgentInterface:CustomerEnabled"))
                throw new InvalidOperationException("Customer MCP requires the identity host.");
            return false;
        }

        // A separate operator gate is required in Production; the feature flags still
        // control each resource. Unknown/custom environments remain unsupported.
        if (!environment.IsDevelopment() && !environment.IsStaging() &&
            !(environment.IsProduction() && configuration.GetValue<bool>("AgentInterface:ProductionEnabled")))
            throw new InvalidOperationException("Service identity requires Development/Staging or explicit Production activation.");

        var connection = configuration.GetConnectionString("ServiceIdentity");
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("A dedicated ServiceIdentity connection string is required.");
        var identityDb = new NpgsqlConnectionStringBuilder(connection);
        var shopConnection = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(identityDb.Database) ||
            (!string.IsNullOrWhiteSpace(shopConnection) &&
             string.Equals(identityDb.Database, new NpgsqlConnectionStringBuilder(shopConnection).Database,
                 StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Service identity must use a separate database.");

        if (!Uri.TryCreate(configuration["ServiceIdentity:Issuer"], UriKind.Absolute, out var issuer) ||
            issuer.Scheme != Uri.UriSchemeHttps || issuer.AbsolutePath != "/api/service-identity/" ||
            issuer.UserInfo.Length != 0 || issuer.Query.Length != 0 || issuer.Fragment.Length != 0)
            throw new InvalidOperationException("Configure an HTTPS issuer ending in /api/service-identity/.");

        var mcpResource = ArticleApprovalAuthority.McpResource(configuration)!;
        var mcpEnabled = configuration.GetValue<bool>("AgentInterface:ServiceEnabled");
        var customerEnabled = configuration.GetValue<bool>("AgentInterface:CustomerEnabled");
        var customerResource = customerEnabled ? CustomerOAuth.Resource(configuration) : null;
        if (customerEnabled) _ = CustomerOAuth.ConsentOrigin(configuration);
        // Resolve persistent certificates before registration so incomplete non-development
        // configuration fails during host construction rather than on the first token request.
        X509Certificate2? signing = null;
        X509Certificate2? encryption = null;
        if (!environment.IsDevelopment())
        {
            signing = LoadCertificate(configuration, "Signing");
            encryption = LoadCertificate(configuration, "Encryption");
            if (signing.Thumbprint == encryption.Thumbprint)
                throw new InvalidOperationException("Signing and encryption certificates must differ.");
        }
        services.AddDbContext<ServiceIdentityDbContext>(options =>
            ServiceIdentityDbContext.Configure(options, connection));

        services.AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore().UseDbContext<ServiceIdentityDbContext>();
                // Provisioning is performed in a separate process; do not cache client permissions/secrets.
                options.DisableEntityCaching();
            })
            .AddServer(options =>
            {
                options.SetIssuer(issuer);
                options.SetTokenEndpointUris(new Uri(issuer, "token"));
                options.SetConfigurationEndpointUris(new Uri(issuer, ".well-known/openid-configuration"),
                    new Uri(issuer.GetLeftPart(UriPartial.Authority) + "/.well-known/oauth-authorization-server/api/service-identity/"));
                if (mcpEnabled) options.RegisterResources(mcpResource);
                options.SetJsonWebKeySetEndpointUris(new Uri(issuer, "jwks"));
                options.AllowClientCredentialsFlow();
                if (customerEnabled)
                {
                    options.SetAuthorizationEndpointUris(new Uri(issuer, "authorize"));
                    options.AllowAuthorizationCodeFlow();
                    options.RequireProofKeyForCodeExchange();
                    options.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2));
                    options.RegisterResources(customerResource!);
                    options.RegisterScopes(CustomerOAuth.Scopes);
                    options.UseAspNetCore().EnableAuthorizationEndpointPassthrough();
                }
                options.RegisterScopes(ServiceIdentityPolicies.ReadScope, ServiceIdentityPolicies.DraftScope, ServiceIdentityPolicies.PublishScope);
                options.SetAccessTokenLifetime(TimeSpan.FromMinutes(5));

                if (environment.IsDevelopment())
                {
                    // Local only: tokens do not survive an application restart.
                    options.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
                }
                else
                {
                    // Staging and Production use stable, distinct RSA keys mounted as secrets.
                    options.AddSigningCertificate(signing!).AddEncryptionCertificate(encryption!);
                }

                options.UseAspNetCore().EnableTokenEndpointPassthrough();
                // Do not disable HTTPS enforcement or OpenIddict client/scope permissions.
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.AddAudiences(ServiceIdentityPolicies.Audience);
                if (mcpEnabled) options.AddAudiences(mcpResource);
                if (customerEnabled) options.AddAudiences(customerResource!);
                options.EnableTokenEntryValidation();
                options.UseAspNetCore();
            });

        // Leave the legacy default Bearer scheme and CatalogWrite policy unchanged.
        services.AddScoped<IAuthorizationHandler, ServiceScopeHandler>();
        if (customerEnabled) CustomerOAuth.AddAuthorization(services);
        services.AddAuthorization(options =>
        {
            ServiceIdentityPolicies.AddPolicy(options, ServiceIdentityPolicies.ReadPolicy,
                ServiceIdentityPolicies.ReadScope);
            ServiceIdentityPolicies.AddPolicy(options, ServiceIdentityPolicies.DraftPolicy,
                ServiceIdentityPolicies.DraftScope);
            ServiceIdentityPolicies.AddPolicy(options, ServiceIdentityPolicies.PublishPolicy,
                ServiceIdentityPolicies.PublishScope);
            ServiceIdentityPolicies.AddPolicy(options, ServiceIdentityPolicies.McpReadPolicy, ServiceIdentityPolicies.ReadScope, mcp: true);
            ServiceIdentityPolicies.AddPolicy(options, ServiceIdentityPolicies.McpDraftPolicy, ServiceIdentityPolicies.DraftScope, mcp: true);
            ServiceIdentityPolicies.AddPolicy(options, ServiceIdentityPolicies.McpPublishPolicy, ServiceIdentityPolicies.PublishScope, mcp: true);
        });
        return true;
    }

    private static X509Certificate2 LoadCertificate(IConfiguration configuration, string name)
    {
        var path = configuration[$"ServiceIdentity:{name}CertificatePath"];
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException($"{name} certificate path is required.");
        var certificate = X509CertificateLoader.LoadPkcs12FromFile(path,
            configuration[$"ServiceIdentity:{name}CertificatePassword"],
            X509KeyStorageFlags.EphemeralKeySet);
        using var key = certificate.GetRSAPrivateKey();
        var now = DateTime.UtcNow;
        if (key is null || key.KeySize < 2048 || certificate.NotBefore.ToUniversalTime() > now ||
            certificate.NotAfter.ToUniversalTime() <= now)
        {
            certificate.Dispose();
            throw new InvalidOperationException($"{name} certificate must have a current RSA private key of at least 2048 bits.");
        }
        return certificate;
    }

    public static void MapServiceIdentityEndpoints(this WebApplication app)
    {
        app.MapPost(TokenPath, IssueToken).AllowAnonymous();
        if (app.Configuration.GetValue<bool>("AgentInterface:CustomerEnabled")) CustomerOAuth.MapEndpoints(app);
        app.MapGet(ProbePath, (ClaimsPrincipal user, HttpContext context, ILoggerFactory loggerFactory) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var clientId = user.GetClaim(Claims.Subject)!;
            loggerFactory.CreateLogger("ServiceIdentity").LogInformation(
                "Service identity probe succeeded for client {ClientId}", clientId);
            return Results.Ok(new { client_id = clientId, scopes = user.GetScopes(), audience = ServiceIdentityPolicies.Audience });
        }).RequireAuthorization(ServiceIdentityPolicies.ReadPolicy);
    }

    private static async Task<IResult> IssueToken(HttpContext context, ILoggerFactory loggerFactory)
    {
        var request = context.GetOpenIddictServerRequest();
        if (request is null)
            return Results.NotFound();

        // OpenIddict has authenticated the confidential client and validated the grant/scope permissions
        // before entering this pass-through endpoint. A direct, unvalidated request cannot issue tokens.
        if (request.IsAuthorizationCodeGrantType())
            return await CustomerOAuth.ExchangeCode(context, request);
        var scopes = request.GetScopes();
        if (!request.IsClientCredentialsGrantType() || string.IsNullOrWhiteSpace(request.ClientId) || CustomerOAuth.ReservedClientId(request.ClientId) ||
            scopes.IsEmpty || scopes.Any(scope => !ServiceIdentityPolicies.IsKnownScope(scope)))
        {
            return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.InvalidScope,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "An explicit permitted article scope is required."
            }), new[] { OpenIddictServerAspNetCoreDefaults.AuthenticationScheme });
        }

        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        var mcp = ArticleApprovalAuthority.IsMcpClient(config, request.ClientId);
        var mcpResource = ArticleApprovalAuthority.McpResource(config);
        var applications = context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
        var client = await applications.FindByClientIdAsync(request.ClientId, context.RequestAborted);
        var hasMcpGrant = client is not null && mcpResource is not null &&
            await applications.HasPermissionAsync(client, Permissions.Prefixes.Resource + mcpResource, context.RequestAborted);
        var resource = mcp ? mcpResource : ServiceIdentityPolicies.Audience;
        var requestedResources = request.GetResources();
        // A persistent resource grant and independent operator marker must agree.
        // Losing either one must not silently issue legacy REST credentials.
        if (client is null || mcp != hasMcpGrant || resource is null || (mcp ? !config.GetValue<bool>("AgentInterface:ServiceEnabled") ||
                !requestedResources.SequenceEqual(new[] { resource }, StringComparer.Ordinal) : !requestedResources.IsEmpty))
            return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = "invalid_target",
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "Request the explicitly granted resource."
            }), new[] { OpenIddictServerAspNetCoreDefaults.AuthenticationScheme });

        // Service client identifier is deliberately NOT a numeric user id and carries no human roles.
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType);
        identity.SetClaim(Claims.Subject, request.ClientId);
        identity.SetScopes(scopes);
        identity.SetResources(resource);
        loggerFactory.CreateLogger("ServiceIdentity").LogInformation(
            "Service token requested for authenticated client {ClientId}", request.ClientId);
        return Results.SignIn(new ClaimsPrincipal(identity),
            authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    public static async Task<bool> TryRunProvisioningAsync(WebApplication app)
    {
        if (await CustomerOAuth.TryRunProvisioningAsync(app)) return true;
        var operation = app.Configuration["t05-service-client"];
        if (string.IsNullOrEmpty(operation))
            return false;
        if (!app.Configuration.GetValue<bool>("ServiceIdentity:Enabled"))
            throw new InvalidOperationException("Service identity is disabled.");
        await using var scope = app.Services.CreateAsyncScope();
        await ServiceClientProvisioning.RunAsync(operation, app.Configuration,
            scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>(),
            scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>(),
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ServiceIdentity"));
        return true;
    }
}
