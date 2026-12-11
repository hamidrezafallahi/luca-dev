using Microsoft.AspNetCore.Authorization;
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

    public static bool IsKnownScope(string scope) => scope is ReadScope or DraftScope or PublishScope;

    public static bool HasServiceScope(ClaimsPrincipal principal, string scope) =>
        principal.Identity?.IsAuthenticated == true &&
        !string.IsNullOrWhiteSpace(principal.GetClaim(Claims.Subject)) &&
        principal.HasScope(scope);

    public static void AddPolicy(AuthorizationOptions options, string name, string scope) =>
        options.AddPolicy(name, policy =>
        {
            policy.AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            policy.RequireAuthenticatedUser();
            policy.AddRequirements(new ServiceScopeRequirement(scope));
        });
}

public sealed record ServiceScopeRequirement(string Scope) : IAuthorizationRequirement;

/// <summary>Check current client permissions as well as the token scope (revocation and scope changes).</summary>
public sealed class ServiceScopeHandler(IOpenIddictApplicationManager applications)
    : AuthorizationHandler<ServiceScopeRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ServiceScopeRequirement requirement)
    {
        if (!ServiceIdentityPolicies.IsKnownScope(requirement.Scope) ||
            !ServiceIdentityPolicies.HasServiceScope(context.User, requirement.Scope))
            return;

        var client = await applications.FindByClientIdAsync(context.User.GetClaim(Claims.Subject)!);
        if (client is null)
            return;

        if (await applications.HasPermissionAsync(client, Permissions.Endpoints.Token) &&
            await applications.HasPermissionAsync(client, Permissions.GrantTypes.ClientCredentials) &&
            await applications.HasPermissionAsync(client, Permissions.Prefixes.Scope + requirement.Scope))
            context.Succeed(requirement);
    }
}
