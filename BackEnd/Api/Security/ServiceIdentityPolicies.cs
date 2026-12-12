using Microsoft.AspNetCore.Authorization;
using global::Application.Capabilities.Content;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Api.Security;

public static class ServiceIdentityPolicies
{
    public const string Audience = "luca-content-api";
    public const string ReadScope = "articles.read";
    public const string DraftScope = "articles.draft.write";
    public const string PublishScope = "articles.publish";
    public const string PublishPolicy = "ServiceArticlesPublish";
    public const string ReadPolicy = "ServiceArticlesRead";
    public const string DraftPolicy = "ServiceArticlesDraftWrite";

    public const string McpReadPolicy = "WorkloadMcpRead";
    public const string McpDraftPolicy = "WorkloadMcpDraft";
    public const string McpPublishPolicy = "WorkloadMcpPublish";

    public static bool IsKnownScope(string scope) => scope is ReadScope or DraftScope or PublishScope;

    public static bool HasServiceScope(ClaimsPrincipal principal, string scope) =>
        principal.Identity?.IsAuthenticated == true &&
        !string.IsNullOrWhiteSpace(principal.GetClaim(Claims.Subject)) &&
        principal.HasScope(scope);

    public static void AddPolicy(AuthorizationOptions options, string name, string scope, bool mcp = false) =>
        options.AddPolicy(name, policy =>
        {
            policy.AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            policy.RequireAuthenticatedUser();
            policy.AddRequirements(new ServiceScopeRequirement(scope, mcp));
        });
}

public sealed record ServiceScopeRequirement(string Scope, bool Mcp = false) : IAuthorizationRequirement;

/// <summary>Check current client permissions as well as the token scope (revocation and scope changes).</summary>
public sealed class ServiceScopeHandler(IOpenIddictApplicationManager applications, IConfiguration config)
    : AuthorizationHandler<ServiceScopeRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ServiceScopeRequirement requirement)
    {
        if (!ServiceIdentityPolicies.IsKnownScope(requirement.Scope) ||
            !ServiceIdentityPolicies.HasServiceScope(context.User, requirement.Scope))
            return;

        var clientId = context.User.GetClaim(Claims.Subject)!;
        if (CustomerOAuth.ReservedClientId(clientId) || clientId.StartsWith(CustomerOAuth.SubjectPrefix, StringComparison.Ordinal)) return;
        var dedicated = ArticleApprovalAuthority.IsMcpClient(config, clientId);
        var expected = requirement.Mcp ? ArticleApprovalAuthority.McpResource(config) : ServiceIdentityPolicies.Audience;
        if (expected is null || dedicated != requirement.Mcp ||
            !context.User.GetAudiences().SequenceEqual(new[] { expected }, StringComparer.Ordinal) ||
            (requirement.Mcp && !config.GetValue<bool>("AgentInterface:ServiceEnabled"))) return;

        var client = await applications.FindByClientIdAsync(clientId);
        if (client is null) return;
        var resource = ArticleApprovalAuthority.McpResource(config);
        var hasMcpGrant = resource is not null &&
            await applications.HasPermissionAsync(client, Permissions.Prefixes.Resource + resource);
        if (hasMcpGrant != requirement.Mcp) return;

        if (await applications.HasPermissionAsync(client, Permissions.Endpoints.Token) &&
            await applications.HasPermissionAsync(client, Permissions.GrantTypes.ClientCredentials) &&
            await applications.HasPermissionAsync(client, Permissions.Prefixes.Scope + requirement.Scope))
            context.Succeed(requirement);
    }
}
