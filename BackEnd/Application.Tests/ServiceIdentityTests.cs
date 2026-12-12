using Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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

    [Theory]
    [InlineData(Environments.Production, false)]
    [InlineData("Custom", true)]
    public void Identity_rejects_unsupported_runtime(string environment, bool optIn)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceIdentity:Enabled"] = "true",
            ["AgentInterface:ProductionEnabled"] = optIn.ToString()
        }).Build();
        var services = new ServiceCollection();
        var error = Assert.Throws<InvalidOperationException>(() => services.AddServiceIdentity(config, builder.Environment));
        Assert.Contains("explicit Production activation", error.Message);
        Assert.Empty(services);
    }

    [Fact]
    public void Production_identity_requires_dedicated_database_https_and_distinct_persistent_certificates()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AgentInterface:ProductionEnabled"] = "true",
            ["ServiceIdentity:Enabled"] = "true",
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=shop_test",
            ["ConnectionStrings:ServiceIdentity"] = "Host=localhost;Database=shop_test",
            ["ServiceIdentity:Issuer"] = "https://localhost/api/service-identity/"
        }).Build();
        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddServiceIdentity(config, builder.Environment));
        Assert.Contains("separate database", error.Message);
        config["ConnectionStrings:ServiceIdentity"] = "Host=localhost;Database=identity_test";
        config["ServiceIdentity:Issuer"] = "http://localhost/api/service-identity/";
        error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddServiceIdentity(config, builder.Environment));
        Assert.Contains("HTTPS issuer", error.Message);
        config["ServiceIdentity:Issuer"] = "https://localhost/api/service-identity/";
        error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddServiceIdentity(config, builder.Environment));
        Assert.Contains("Signing certificate path", error.Message);

        var directory = Directory.CreateTempSubdirectory("luca-mcp-cert-");
        try
        {
            const string password = "synthetic-test-only";
            string CreateCertificate(string name)
            {
                using var rsa = RSA.Create(2048);
                var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                var path = Path.Combine(directory.FullName, name + ".pfx");
                File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
                return path;
            }
            config["ServiceIdentity:SigningCertificatePath"] = CreateCertificate("signing");
            config["ServiceIdentity:SigningCertificatePassword"] = password;
            config["ServiceIdentity:EncryptionCertificatePath"] = config["ServiceIdentity:SigningCertificatePath"];
            config["ServiceIdentity:EncryptionCertificatePassword"] = password;
            error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddServiceIdentity(config, builder.Environment));
            Assert.Contains("certificates must differ", error.Message);
            config["ServiceIdentity:EncryptionCertificatePath"] = CreateCertificate("encryption");
            Assert.True(builder.Services.AddServiceIdentity(config, builder.Environment));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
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
