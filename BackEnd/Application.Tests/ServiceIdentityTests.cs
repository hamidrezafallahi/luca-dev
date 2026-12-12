using Api.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using System.Security.Claims;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Application.Tests;

public class ServiceIdentityTests
{
    [Fact]
    public void Descriptor_grants_only_requested_scope_and_client_credentials()
    {
        var descriptor = ServiceClientProvisioning.CreateDescriptor("studio-test",
            new string('x', 43), [ServiceIdentityPolicies.ReadScope]);
        Assert.Equal(ClientTypes.Confidential, descriptor.ClientType);
        Assert.Contains(Permissions.Endpoints.Token, descriptor.Permissions);
        Assert.Contains(Permissions.GrantTypes.ClientCredentials, descriptor.Permissions);
        Assert.Contains(Permissions.Prefixes.Scope + ServiceIdentityPolicies.ReadScope, descriptor.Permissions);
        Assert.Equal(3, descriptor.Permissions.Count);
    }

    [Theory]
    [InlineData("articles.delete")]
    [InlineData("users.admin")]
    [InlineData("offline_access")]
    public void Descriptor_rejects_unimplemented_scopes(string scope)
    {
        Assert.Throws<InvalidOperationException>(() => ServiceClientProvisioning.CreateDescriptor(
            "studio-test", new string('x', 43), [scope]));
    }

    [Fact]
    public void Publish_permission_requires_explicit_grant()
    {
        var descriptor = ServiceClientProvisioning.CreateDescriptor("studio-publish",
            new string('x', 43), [ServiceIdentityPolicies.PublishScope]);
        Assert.Contains(Permissions.Prefixes.Scope + ServiceIdentityPolicies.PublishScope, descriptor.Permissions);
        Assert.DoesNotContain(Permissions.Prefixes.Scope + ServiceIdentityPolicies.DraftScope, descriptor.Permissions);
        Assert.DoesNotContain(Permissions.Prefixes.Scope + ServiceIdentityPolicies.ReadScope, descriptor.Permissions);
    }

    [Fact]
    public void Workload_resource_permission_is_explicit_and_never_implicit()
    {
        var resource = "https://api.example.test/mcp/service";
        var descriptor = ServiceClientProvisioning.CreateDescriptor("studio-mcp", new string('x', 43),
            [ServiceIdentityPolicies.ReadScope], resource);
        Assert.Contains(Permissions.Prefixes.Resource + resource, descriptor.Permissions);
        Assert.Equal(4, descriptor.Permissions.Count);
        Assert.Throws<InvalidOperationException>(() => ServiceClientProvisioning.CreateDescriptor(
            "studio-mcp", new string('x', 43), [ServiceIdentityPolicies.ReadScope], "https://api.example.test/other"));
    }

    [Fact]
    public void Descriptor_rejects_short_secrets_and_empty_scopes()
    {
        Assert.Throws<InvalidOperationException>(() => ServiceClientProvisioning.CreateDescriptor(
            "studio-test", "short", [ServiceIdentityPolicies.ReadScope]));
        Assert.Throws<InvalidOperationException>(() => ServiceClientProvisioning.CreateDescriptor(
            "studio-test", new string('x', 43), []));
    }

    [Fact]
    public void Scope_predicate_requires_authentication_subject_and_exact_scope()
    {
        var identity = new ClaimsIdentity("test");
        identity.SetClaim(Claims.Subject, "studio-test");
        identity.SetScopes(ServiceIdentityPolicies.ReadScope);
        var principal = new ClaimsPrincipal(identity);
        Assert.True(ServiceIdentityPolicies.HasServiceScope(principal, ServiceIdentityPolicies.ReadScope));
        Assert.False(ServiceIdentityPolicies.HasServiceScope(principal, ServiceIdentityPolicies.DraftScope));
        Assert.False(ServiceIdentityPolicies.HasServiceScope(new ClaimsPrincipal(
            new ClaimsIdentity()), ServiceIdentityPolicies.ReadScope));
        Assert.False(ServiceIdentityPolicies.HasServiceScope(new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "legacy")),
            ServiceIdentityPolicies.ReadScope));
    }

    [Fact]
    public void Feature_disabled_by_default_does_not_register_services()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        // Environment must not be dereferenced at all when the feature is disabled.
        Assert.False(services.AddServiceIdentity(config, null!));
        Assert.Empty(services);
    }
}
