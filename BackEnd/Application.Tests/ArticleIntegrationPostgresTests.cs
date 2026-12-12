using Application.Queries;
using Application.Commands;
using Application.Capabilities.Catalog;
using OnlineShop.Infrastructure.Repositories;
using Application.Capabilities.Content;
using Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Application.Tests;

public sealed class ArticleIntegrationPostgresFactAttribute : FactAttribute
{
    public ArticleIntegrationPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")))
            Skip = "T05_CONTENT_TEST_CONNECTION not supplied; disposable PostgreSQL test not run.";
    }
}

public sealed class ArticleIntegrationPostgresTheoryAttribute : TheoryAttribute
{
    public ArticleIntegrationPostgresTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")))
            Skip = "T05_CONTENT_TEST_CONNECTION not supplied; disposable PostgreSQL test not run.";
    }
}

public sealed class ArticleIntegrationPostgresTests
{
    [ArticleIntegrationPostgresFact]
    public async Task Draft_approval_publish_and_reconciliation_are_owned_and_atomic()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        await using var db = new AppDbContext(options);
        var suffix = Guid.NewGuid().ToString("N");
        var author = User.Create("Studio Author", "author-" + suffix + "@example.test", "09000000001", "");
        author.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "ContentEditor"), 0);
        author.ChangePassword("test-only-not-a-real-password-hash", 0);
        author.SetSlug("author-" + suffix, 0);
        var admin = User.Create("Studio Admin", "admin-" + suffix + "@example.test", "09000000002", "");
        admin.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "Admin"), 0);
        admin.ChangePassword("test-only-not-a-real-password-hash", 0);
        admin.SetSlug("admin-" + suffix, 0);
        db.Users.AddRange(author, admin);
        await db.SaveChangesAsync();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ContentIntegration:Enabled"] = "true",
            ["ContentIntegration:PublishEnabled"] = "true",
            ["ContentIntegration:PublicBaseUrl"] = "https://example.test/",
            ["ContentIntegration:Authors:studio-a"] = author.Id.ToString(),
            ["ContentIntegration:Authors:studio-b"] = author.Id.ToString()
        }).Build();

        var input = ArticleIntegrationTests.Draft(suffix);
        ArticleCapabilityHandler Handler(AppDbContext context) => new(new ArticleIntegrationStore(context),
            new BlogContentQualityService(new BlogRepository(context)), config);
        var handler = Handler(db);
        var command = new CreateArticleDraft("studio-a", "draft-1-" + suffix, input);
        var ct = CancellationToken.None;

        // Two independent contexts race on exactly the same idempotency key.
        await using var otherDb = new AppDbContext(options);
        var outcomes = await Task.WhenAll(handler.Handle(command, ct), Handler(otherDb).Handle(command, ct));
        Assert.Contains(outcomes, result => result.StatusCode == 201);
        Assert.All(outcomes, result => Assert.Contains(result.StatusCode, new[] { 200, 201, 409 }));
        db.ChangeTracker.Clear();
        var replay = await handler.Handle(command, ct);
        Assert.Equal(200, replay.StatusCode);
        var receipt = JsonSerializer.SerializeToElement(replay.Payload);
        var id = int.Parse(receipt.GetProperty("id").GetString()!);
        var revision = new ArticleRevisionInput(input.Revision, input.ContentHash,
            receipt.GetProperty("snapshot_hash").GetString(), input.IntentId, "studio-a");
        Assert.Equal("draft", receipt.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, receipt.GetProperty("url").ValueKind);
        Assert.Equal(1, await db.Blogs.CountAsync(b => b.Slug == input.Slug));
        Assert.False((await db.Blogs.SingleAsync(b => b.Id == id)).IsActive);
        Assert.Equal(409, (await handler.Handle(command with { Input = input with { IntentId = "different" } }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(command with { Key = "draft-other-" + suffix }, ct)).StatusCode);

        // Old public read APIs cannot return a draft to anonymous callers, even with admin-style flags.
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var blogQueries = new BlogQueryHandler(new BlogRepository(db), null!, http);
        Assert.False((await blogQueries.Handle(new GetBlogByIdQuery { Id = id }, ct)).IsSuccess);
        var publicSlugs = await blogQueries.Handle(new GetAllBlogsSlugsQuery { IncludeInactive = true }, ct);
        Assert.DoesNotContain(publicSlugs.Data, x => x.Id == id);
        var publicList = await blogQueries.Handle(new GetBlogsQuery { Q = input.Slug, OnlyActives = false }, ct);
        Assert.Equal(0, publicList.Data.TotalCount);
        http.HttpContext!.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Admin")], "legacy"));
        Assert.True((await blogQueries.Handle(new GetBlogByIdQuery { Id = id }, ct)).IsSuccess);

        // The legacy endpoint's ContentEditor/Admin roles must not bypass integration approval.
        var legacy = new BlogCommandHandler(new BlogRepository(db), null!, http, null!, null!,
            new ArticleIntegrationStore(db));
        foreach (var actor in new[] { author, admin })
        {
            http.HttpContext!.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, actor.Id.ToString()),
                 new Claim(ClaimTypes.Role, actor == author ? "ContentEditor" : "Admin")], "legacy"));
            var denied = await legacy.Handle(new ActiveBlogCommand { Id = id, IsActive = true }, ct);
            Assert.True(denied.IsForbidden);
            Assert.False((await db.Blogs.SingleAsync(b => b.Id == id)).IsActive);
        }
        // Unlinked ordinary blogs keep their existing activation semantics.
        var ordinary = ArticleValidation.ToBlog(ArticleValidation.NormalizeDraft(
            ArticleIntegrationTests.Draft("ordinary-" + suffix)), author.Id);
        db.Blogs.Add(ordinary);
        await db.SaveChangesAsync();
        Assert.True((await legacy.Handle(new ActiveBlogCommand { Id = ordinary.Id, IsActive = true }, ct)).IsSuccess);
        Assert.True(ordinary.IsActive);

        var publish = new PublishArticleDraft("studio-a", "publish-1-" + suffix, id, revision);
        Assert.Equal(404, (await handler.Handle(new GetArticleOperation("studio-b", command.Key), ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(publish with { ClientId = "studio-b" }, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(publish, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(new PreviewArticleDraft(author.Id, id), ct)).StatusCode);
        var preview = await handler.Handle(new PreviewArticleDraft(admin.Id, id), ct);
        Assert.Equal(200, preview.StatusCode);
        Assert.Equal("studio-a", JsonSerializer.SerializeToElement(preview.Payload).GetProperty("receipt").GetProperty("client_id").GetString());
        Assert.Equal(403, (await handler.Handle(new ApproveArticleDraft(author.Id, id, revision), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new ApproveArticleDraft(admin.Id, id, revision with { SnapshotHash = "wrong" }), ct)).StatusCode);
        Assert.Equal(200, (await handler.Handle(new ApproveArticleDraft(admin.Id, id, revision), ct)).StatusCode);

        // Changing the article after approval blocks publication, even with the original approval hash.
        var blog = await db.Blogs.SingleAsync(b => b.Id == id);
        var oldTitle = blog.TitleFa;
        blog.Update(admin.Id, titleFa: "edited after approval");
        await db.SaveChangesAsync();
        Assert.Equal(409, (await handler.Handle(publish, ct)).StatusCode);
        Assert.False(blog.IsActive);
        blog.Update(admin.Id, titleFa: oldTitle);
        await db.SaveChangesAsync();

        // Restoring the original text still requires fresh approval because the edit timestamp changed.
        Assert.Equal(409, (await handler.Handle(publish, ct)).StatusCode);
        Assert.Equal(200, (await handler.Handle(new ApproveArticleDraft(admin.Id, id, revision), ct)).StatusCode);
        config["ContentIntegration:PublishEnabled"] = "false";
        Assert.Equal(403, (await handler.Handle(publish, ct)).StatusCode);
        config["ContentIntegration:PublishEnabled"] = "true";
        var published = await handler.Handle(publish, ct);
        Assert.Equal(200, published.StatusCode);
        var live = JsonSerializer.SerializeToElement(published.Payload);
        Assert.Equal("published", live.GetProperty("status").GetString());
        Assert.Equal("https://example.test/fa/blog/" + input.Slug, live.GetProperty("url").GetString());
        Assert.Equal(200, (await handler.Handle(publish, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(publish with { Key = "publish-other-" + suffix }, ct)).StatusCode);
        var op = await handler.Handle(new GetArticleOperation("studio-a", publish.Key), ct);
        Assert.Equal("published", JsonSerializer.SerializeToElement(op.Payload).GetProperty("status").GetString());
        Assert.Equal(404, (await handler.Handle(new GetArticleOperation("studio-b", publish.Key), ct)).StatusCode);
        var audit = await db.ArticleIntegrationLinks.SingleAsync(x => x.BlogId == id);
        Assert.Equal("studio-a", audit.ClientId);
        Assert.Equal(admin.Id, audit.ApprovedBy);
        Assert.NotNull(audit.PublishedAt);

        // An external human unpublish is reported as changed, not a second successful publication.
        Assert.True((await legacy.Handle(new ActiveBlogCommand { Id = id, IsActive = false }, ct)).IsSuccess);
        Assert.False(blog.IsActive);
        Assert.True((await legacy.Handle(new ActiveBlogCommand { Id = id, IsActive = true }, ct)).IsForbidden);
        var changed = JsonSerializer.SerializeToElement((await handler.Handle(new GetArticleOperation("studio-a", publish.Key), ct)).Payload);
        Assert.Equal("changed", changed.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("url").ValueKind);
    }
    [ArticleIntegrationPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delegated_approval_is_bound_to_client_revision_destination_and_one_publication(bool mcp)
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var suffix = Guid.NewGuid().ToString("N");
        var author = User.Create("Delegated Author", "delegated-" + suffix + "@example.test", "09000000003", "");
        author.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "ContentEditor"), 0);
        author.ChangePassword("test-only-not-a-real-password-hash", 0);
        author.SetSlug("delegated-" + suffix, 0);
        var admin = User.Create("Delegated Admin", "delegated-admin-" + suffix + "@example.test", "09000000009", "");
        admin.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "Admin"), 0);
        admin.ChangePassword("test-only-not-a-real-password-hash", 0);
        admin.SetSlug("delegated-admin-" + suffix, 0);
        db.Users.AddRange(author, admin);
        await db.SaveChangesAsync();
        using var rsa = RSA.Create(2048);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ContentIntegration:Enabled"] = "true",
            ["ContentIntegration:PublishEnabled"] = "true",
            ["ContentIntegration:DelegatedApprovalEnabled"] = "true",
            ["ContentIntegration:PublicBaseUrl"] = "https://example.test/",
            ["ServiceIdentity:Issuer"] = "https://api.example.test/api/service-identity/",
            ["ContentIntegration:Authors:studio-signed"] = author.Id.ToString(),
            ["ContentIntegration:RequiredDelegatedApprovalClients:studio-signed"] = "true",
            ["ServiceIdentity:WorkloadMcpClients:studio-signed"] = mcp ? "true" : "false",
            ["ContentIntegration:ApprovalAuthorities:studio-signed:KeyId"] = "test-key",
            ["ContentIntegration:ApprovalAuthorities:studio-signed:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem()
        }).Build();
        var handler = new ArticleCapabilityHandler(new ArticleIntegrationStore(db),
            new BlogContentQualityService(new BlogRepository(db)), config);
        var ct = CancellationToken.None;
        var input = ArticleIntegrationTests.Draft(suffix);
        var draft = await handler.Handle(new CreateArticleDraft("studio-signed", "draft-" + suffix, input), ct);
        Assert.Equal(201, draft.StatusCode);
        db.ChangeTracker.Clear();
        var receipt = JsonSerializer.SerializeToElement(draft.Payload);
        var id = int.Parse(receipt.GetProperty("id").GetString()!);
        var link = await db.ArticleIntegrationLinks.Include(x => x.Blog).SingleAsync(x => x.BlogId == id);
        var rev = new ArticleRevisionInput(input.Revision, input.ContentHash, link.SnapshotHash, input.IntentId, "studio-signed");
        var key = "publish-" + suffix;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var approval = new SignedArticleApproval("test-key", "approval-" + suffix, "owner-1", 1,
            receipt.GetProperty("draft_version").GetString(), now, now + 90, null);
        var expectedAudience = mcp ? "https://api.example.test/mcp/service" : "https://api.example.test";
        SignedArticleApproval Sign(SignedArticleApproval a, string? audience = null, string? operation = null) =>
            a with { Signature = Convert.ToBase64String(rsa.SignData(
                ArticleApprovalAuthority.Message(audience ?? expectedAudience, link, operation ?? key, a,
                    "https://example.test/fa/blog/" + link.Blog.Slug), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) };
        var command = new PublishArticleDraft("studio-signed", key, id, rev);
        Assert.Equal(403, (await handler.Handle(command, ct)).StatusCode);
        foreach (var bad in new[] { Sign(approval, "https://other.example.test"), Sign(approval, mcp ? "https://api.example.test" : "https://api.example.test/mcp/service"), Sign(approval, operation: "publish-other"),
            Sign(approval) with { ApproverId = "other" }, Sign(approval with { IssuedAt = now - 121, ExpiresAt = now - 1 }),
            Sign(approval with { DraftVersion = "1" }), Sign(approval with { KeyId = "unknown" }) })
            Assert.Equal(403, (await handler.Handle(command with { Input = rev with { Approval = bad } }, ct)).StatusCode);
        var signed = Sign(approval);
        if (mcp)
        {
            // Same API resource, key, slug, approval and operation; only public
            // origin drifts. Deny before consuming approval or activating Blog.
            config["ContentIntegration:PublicBaseUrl"] = "https://other.example.test/";
            try
            {
                Assert.Equal(403, (await handler.Handle(command with { Input = rev with { Approval = signed } }, ct)).StatusCode);
                Assert.False(link.Blog.IsActive);
                Assert.Null(link.PublishKey);
                Assert.Null(link.ExternalApprovalId);
            }
            finally { config["ContentIntegration:PublicBaseUrl"] = "https://example.test/"; }
        }
        // Removing the key during revocation must not enable human-approval fallback.
        // Rebuild without the entire subtree: assigning null to existing in-memory
        // keys can leave child keys discoverable by GetSection().Exists().
        var revokedConfig = new ConfigurationBuilder().AddInMemoryCollection(config.AsEnumerable()
            .Where(x => !x.Key.StartsWith("ContentIntegration:ApprovalAuthorities", StringComparison.OrdinalIgnoreCase)))
            .Build();
        Assert.False(revokedConfig.GetSection("ContentIntegration:ApprovalAuthorities:studio-signed").Exists());
        Assert.True(ArticleApprovalAuthority.IsConfigured(revokedConfig, "studio-signed"));
        Assert.Null(ArticleApprovalAuthority.KeyId(revokedConfig, "studio-signed"));
        var revokedHandler = new ArticleCapabilityHandler(new ArticleIntegrationStore(db),
            new BlogContentQualityService(new BlogRepository(db)), revokedConfig);
        Assert.Equal(403, (await revokedHandler.Handle(new ApproveArticleDraft(admin.Id, id, rev), ct)).StatusCode);
        Assert.Equal(403, (await revokedHandler.Handle(command, ct)).StatusCode);
        Assert.Equal(403, (await revokedHandler.Handle(command with { Input = rev with { Approval = signed } }, ct)).StatusCode);
        config["ContentIntegration:DelegatedApprovalEnabled"] = "false";
        Assert.Equal(403, (await handler.Handle(command with { Input = rev with { Approval = signed } }, ct)).StatusCode);
        config["ContentIntegration:DelegatedApprovalEnabled"] = "true";

        // Rotate key ID and actual RSA material before consuming the old approval.
        // The old assertion is still within its lifetime but must fail closed.
        using var replacementRsa = RSA.Create(2048);
        config["ContentIntegration:ApprovalAuthorities:studio-signed:KeyId"] = "test-key-rotated";
        config["ContentIntegration:ApprovalAuthorities:studio-signed:PublicKeyPem"] = replacementRsa.ExportSubjectPublicKeyInfoPem();
        Assert.Equal("test-key-rotated", ArticleApprovalAuthority.KeyId(config, "studio-signed"));
        Assert.Equal(403, (await handler.Handle(command with { Input = rev with { Approval = signed } }, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(command, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(new ApproveArticleDraft(admin.Id, id, rev), ct)).StatusCode);

        var rotatedNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var replacementApproval = approval with
        {
            KeyId = "test-key-rotated", ApprovalId = "approval-rotated-" + suffix,
            IssuedAt = rotatedNow, ExpiresAt = rotatedNow + 90
        };
        // Relabeling or even signing a fresh message with the old private key cannot
        // make it valid under the replacement public key.
        Assert.Equal(403, (await handler.Handle(command with { Input = rev with
            { Approval = Sign(replacementApproval) } }, ct)).StatusCode);
        Assert.False(link.Blog.IsActive);
        Assert.Null(link.PublishKey);
        Assert.Null(link.ExternalApprovalId);
        var persistedBefore = await db.ArticleIntegrationLinks.AsNoTracking().Include(x => x.Blog)
            .SingleAsync(x => x.BlogId == id, ct);
        Assert.False(persistedBefore.Blog.IsActive);
        Assert.Null(persistedBefore.PublishKey);
        Assert.Null(persistedBefore.ExternalApprovalId);

        var replacementSigned = replacementApproval with
        {
            Signature = Convert.ToBase64String(replacementRsa.SignData(
                ArticleApprovalAuthority.Message(expectedAudience, link, key, replacementApproval,
                    "https://example.test/fa/blog/" + link.Blog.Slug),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        };
        Assert.Equal(200, (await handler.Handle(command with { Input = rev with { Approval = replacementSigned } }, ct)).StatusCode);
        Assert.True(link.Blog.IsActive);
        Assert.Null(link.ApprovedBy);
        Assert.Equal(replacementApproval.ApprovalId, link.ExternalApprovalId);
        Assert.Equal(replacementApproval.ApproverId, link.ExternalApproverId);
        Assert.Equal("test-key-rotated", link.ApprovalKeyId);
        Assert.NotNull(link.ApprovalSignatureHash);
        // A previously committed receipt is not a new authorization. Revoking the
        // signing authority must preserve reconciliation, not enable another write.
        Assert.Equal(200, (await revokedHandler.Handle(command, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(command with { Key = "publish-other-" + suffix, Input = rev with { Approval = signed } }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(command with { Key = "publish-other-" + suffix, Input = rev with { Approval = replacementSigned } }, ct)).StatusCode);
        var persistedAfter = await db.ArticleIntegrationLinks.AsNoTracking().Include(x => x.Blog)
            .SingleAsync(x => x.BlogId == id, ct);
        Assert.True(persistedAfter.Blog.IsActive);
        Assert.Equal(key, persistedAfter.PublishKey);
        Assert.Equal(replacementApproval.ApprovalId, persistedAfter.ExternalApprovalId);
        Assert.Equal("test-key-rotated", persistedAfter.ApprovalKeyId);
    }

    [ArticleIntegrationPostgresFact]
    public async Task Public_catalog_capability_filters_hidden_entities_and_bounds_results()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var term = "catalog-" + Guid.NewGuid().ToString("N");
        var category = Category.Create(term, "", term, "", false, true, null, 0, term);
        var hiddenCategory = Category.Create(term + "-hidden", "", term + "-hidden", "", false, true, null, 0, term + "-hidden");
        hiddenCategory.SetActive(false, 0);
        var brand = Brand.Create(term, "", 0, term);
        var hiddenBrand = Brand.Create(term + "-hidden", "", 0, term + "-hidden");
        hiddenBrand.SetActive(false, 0);
        db.Categories.AddRange(category, hiddenCategory);
        db.Brands.AddRange(brand, hiddenBrand);
        await db.SaveChangesAsync();
        Product Make(string suffix, int categoryId, int brandId) =>
            Product.Create(term + suffix, "", categoryId, brandId, 0, term + suffix);
        var visible = Make("-visible", category.Id, brand.Id);
        var visibleSecond = Make("-visible-second", category.Id, brand.Id);
        var inactive = Make("-inactive", category.Id, brand.Id);
        inactive.SetActive(false, 0);
        var deleted = Make("-deleted", category.Id, brand.Id);
        deleted.Delete(0);
        var badCategory = Make("-hidden-category", hiddenCategory.Id, brand.Id);
        var badBrand = Make("-hidden-brand", category.Id, hiddenBrand.Id);
        db.Products.AddRange(visible, visibleSecond, inactive, deleted, badCategory, badBrand);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var handler = new SearchPublicProductsHandler(new ProductRepository(db));
        var result = await handler.Handle(new SearchPublicProducts(term, 20), CancellationToken.None);
        Assert.True(result.Ok);
        Assert.Equal(new[] { visible.Id, visibleSecond.Id }.OrderBy(x => x).ToArray(),
            result.Products.Select(x => x.Id).ToArray());
        var limited = await handler.Handle(new SearchPublicProducts(term, 1), CancellationToken.None);
        Assert.Single(limited.Products);
        Assert.False((await handler.Handle(new SearchPublicProducts(term, 21), CancellationToken.None)).Ok);
    }


    [ArticleIntegrationPostgresFact]
    public async Task Private_account_operations_enforce_persisted_identity_and_address_ownership()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var ct = CancellationToken.None;
        var suffix = Guid.NewGuid().ToString("N");
        var customerRole = await db.Roles.SingleAsync(r => r.RoleName == "Customer");
        var adminRole = await db.Roles.SingleAsync(r => r.RoleName == "Admin");
        var superRole = await db.Roles.SingleAsync(r => r.RoleName == "SuperAdmin");
        var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
        User Make(string label, Role role)
        {
            var user = User.Create(label, label + "-" + suffix + "@example.test", "09000000008", "");
            user.SetRole(role, 0);
            user.SetSlug(label + "-" + suffix, 0);
            user.ChangePassword(hasher.HashPassword(user, "test-password"), 0);
            return user;
        }
        var owner = Make("owner", customerRole);
        var other = Make("other", customerRole);
        var admin = Make("admin", adminRole);
        var disabled = Make("disabled", customerRole);
        var superior = Make("superior", superRole);
        disabled.SetActive(false, 0);
        db.Users.AddRange(owner, other, admin, disabled, superior);
        await db.SaveChangesAsync(ct);

        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        void SignIn(User? user, string claimedRole = "Customer") =>
            accessor.HttpContext!.User = user == null ? new ClaimsPrincipal(new ClaimsIdentity()) :
                new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Role, claimedRole)], "test"));

        var users = new UserRepository(db);
        var addresses = new UserAddressRepository(db);
        var offers = new ProductOfferRepository(db);
        var queries = new Application.Handler.QueryHandler.UserQueryHandler(users, null!, addresses,
            new RateRepository(db), accessor, offers);
        var commands = new Application.Handler.CommandHandler.UserCommandsHandler(users, offers, null!, addresses, accessor);
        var identity = new UserCommandHandler(users, null!, hasher, null!, new RefreshTokenRepository(db),
            new Infrastructure.Repository.RoleRepository(db), accessor);

        AddUserAddressCommand NewAddress(int? target = null) => new()
        {
            UserId = target, Name = "Recipient", PhoneNumber = "09000000008",
            City = "City", State = "State", PostalCode = "1234567890", FullAddress = "Test address"
        };
        var ownAddress = UserAddress.Create(owner.Id, "Original", "09000000008", "City", "State", "1234567890", "Private address", owner.Id);
        ownAddress.SetDefault(true, owner.Id);
        var otherAddress = UserAddress.Create(other.Id, "Other", "09000000008", "City", "State", "1234567890", "Other private address", other.Id);
        db.Addresses.AddRange(ownAddress, otherAddress);
        await db.SaveChangesAsync(ct);
        var ownId = ownAddress.Id;
        var otherId = otherAddress.Id;

        SignIn(null);
        Assert.True((await queries.Handle(new GetAddressesQuery(), ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetUserAddressByIdQuery { Id = ownId }, ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetUserAddressByUserIdQuery { UserId = owner.Id }, ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetUserAddressByUserQuery(), ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetDefaultUserAddressByUserIdQuery(), ct)).IsUnauthorized);
        Assert.True((await commands.Handle(NewAddress(), ct)).IsUnauthorized);
        Assert.True((await commands.Handle(new UpdateUserAddressCommand { Id = ownId }, ct)).IsUnauthorized);
        Assert.True((await commands.Handle(new DeleteUserAddressCommand { Id = ownId }, ct)).IsUnauthorized);
        Assert.True((await commands.Handle(new ActiveUserAddressCommand { Id = ownId }, ct)).IsUnauthorized);
        Assert.True((await commands.Handle(new SetDefaultUserAddressCommand { Id = ownId }, ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetUsersQuery(), ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetUsers4selectOptionQuery(), ct)).IsUnauthorized);
        Assert.Null((await queries.Handle(new GetUserByIdQuery { IdOrSlug = owner.Slug }, ct)).Data);
        Assert.DoesNotContain((await queries.Handle(new GetAllUsersSlugsQuery(), ct)).Data, x => x.Id == owner.Id);

        SignIn(owner, "Admin"); // a stale/spoofed claim never grants staff authority.
        Assert.True((await queries.Handle(new GetAddressesQuery(), ct)).IsForbidden);
        Assert.True((await queries.Handle(new GetUsersQuery(), ct)).IsForbidden);
        Assert.True((await queries.Handle(new GetUsers4selectOptionQuery(), ct)).IsForbidden);
        Assert.Null((await queries.Handle(new GetUserByIdQuery { IdOrSlug = other.Id.ToString() }, ct)).Data);
        Assert.Equal(owner.Email, (await queries.Handle(new GetUserByIdQuery { IdOrSlug = owner.Id.ToString() }, ct)).Data.Email);
        Assert.Equal(owner.Id, (await queries.Handle(new GetUserAddressByIdQuery { Id = ownId }, ct)).Data.UserId);
        Assert.Equal(ownId, Assert.Single((await queries.Handle(new GetUserAddressByUserQuery(), ct)).Data).Id);
        Assert.Equal(ownId, (await queries.Handle(new GetDefaultUserAddressByUserIdQuery(), ct)).Data.Id);
        Assert.True((await queries.Handle(new GetUserAddressByIdQuery { Id = otherId }, ct)).IsForbidden);
        Assert.True((await queries.Handle(new GetUserAddressByUserIdQuery { UserId = other.Id }, ct)).IsForbidden);
        Assert.True((await commands.Handle(NewAddress(other.Id), ct)).IsForbidden);
        Assert.True((await commands.Handle(new UpdateUserAddressCommand { Id = otherId, Name = "Changed" }, ct)).IsForbidden);
        Assert.True((await commands.Handle(new UpdateUserAddressCommand { Id = ownId, UserId = other.Id }, ct)).IsForbidden);
        Assert.True((await commands.Handle(new DeleteUserAddressCommand { Id = otherId }, ct)).IsForbidden);
        Assert.True((await commands.Handle(new ActiveUserAddressCommand { Id = otherId, IsActive = false }, ct)).IsForbidden);
        Assert.True((await commands.Handle(new SetDefaultUserAddressCommand { Id = otherId }, ct)).IsForbidden);
        Assert.True(ownAddress.IsDefault);
        Assert.True(otherAddress.IsActive);
        Assert.False(otherAddress.IsDeleted);
        Assert.Equal("Other", otherAddress.Name);
        Assert.True((await commands.Handle(new UpdateUserProfileCommand { UserId = other.Id, FullName = "Changed" }, ct)).IsForbidden);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ChangeUserPasswordCommand(other.Id, "test-password", "new-password"), ct)).IsForbidden);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ChangeUserPasswordByAdminCommand(other.Id, "new-password"), ct)).IsForbidden);
        Assert.True((await identity.Handle(new global::SetUserRoleCommand { UserId = owner.Id, RoleId = adminRole.Id }, ct)).IsForbidden);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ActiveUserCommand { Id = other.Id, IsActive = false }, ct)).IsForbidden);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.DeleteUserCommand { Id = other.Id }, ct)).IsForbidden);

        Assert.True((await commands.Handle(new UpdateUserProfileCommand { UserId = owner.Id, FullName = "Updated owner" }, ct)).IsSuccess);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ChangeUserPasswordCommand(owner.Id, "test-password", "new-password"), ct)).IsSuccess);
        var created = await commands.Handle(NewAddress(), ct);
        Assert.True(created.IsSuccess);
        var newId = created.Data.Id!.Value;
        Assert.Equal(owner.Id, (await queries.Handle(new GetUserAddressByIdQuery { Id = newId }, ct)).Data.UserId);
        Assert.True((await commands.Handle(new UpdateUserAddressCommand { Id = newId, Name = "Updated recipient" }, ct)).IsSuccess);
        Assert.True((await commands.Handle(new SetDefaultUserAddressCommand { Id = newId }, ct)).IsSuccess);
        Assert.False(ownAddress.IsDefault);
        Assert.True((await commands.Handle(new ActiveUserAddressCommand { Id = newId, IsActive = false }, ct)).IsSuccess);
        Assert.True((await commands.Handle(new SetDefaultUserAddressCommand { Id = newId }, ct)).IsForbidden);
        Assert.Null((await queries.Handle(new GetDefaultUserAddressByUserIdQuery(), ct)).Data);
        Assert.True((await commands.Handle(new ActiveUserAddressCommand { Id = newId, IsActive = true }, ct)).IsSuccess);
        Assert.True((await commands.Handle(new DeleteUserAddressCommand { Id = newId }, ct)).IsSuccess);

        var disabledSession = RefreshToken.Create("disabled-" + suffix, "fixture", DateTime.UtcNow.AddMinutes(10),
            DateTime.UtcNow.AddDays(1), disabled.Id, "127.0.0.1", "fixture", disabled.Id);
        db.RefreshTokens.Add(disabledSession);
        await db.SaveChangesAsync(ct);
        SignIn(disabled, "Admin");
        Assert.True((await queries.Handle(new GetUserAddressByUserQuery(), ct)).IsUnauthorized);
        Assert.True((await queries.Handle(new GetUserByIdQuery { IdOrSlug = disabled.Slug }, ct)).IsUnauthorized);
        Assert.True((await commands.Handle(NewAddress(), ct)).IsUnauthorized);
        Assert.True((await commands.Handle(new UpdateUserProfileCommand { UserId = disabled.Id, FullName = "Changed" }, ct)).IsUnauthorized);
        Assert.False((await identity.Handle(new Application.Commands.IdentityManagerCommands.LoginCommand { EmailOrPhone = disabled.Email, Password = "test-password" }, ct)).IsSuccess);

        Assert.False((await identity.Handle(new Application.Commands.IdentityManagerCommands.RefreshTokenCommand
            { RefreshToken = disabledSession.Token }, ct)).IsSuccess);

        SignIn(admin, "Admin");
        var staffList = await queries.Handle(new GetUsersQuery { Q = "owner" }, ct);
        Assert.True(staffList.IsSuccess);
        Assert.Contains(staffList.Data.Records, u => u.Id == owner.Id && u.Email == owner.Email);
        Assert.True((await queries.Handle(new GetAddressesQuery { Q = "Private address" }, ct)).IsSuccess);
        Assert.Equal(other.Id, (await queries.Handle(new GetUserAddressByIdQuery { Id = otherId }, ct)).Data.UserId);
        Assert.True((await queries.Handle(new GetUserAddressByUserIdQuery { UserId = other.Id }, ct)).IsSuccess);
        Assert.Equal(other.Email, (await queries.Handle(new GetUserByIdQuery { IdOrSlug = other.Slug }, ct)).Data.Email);
        Assert.Null((await queries.Handle(new GetUserByIdQuery { IdOrSlug = superior.Slug }, ct)).Data);
        Assert.True((await commands.Handle(new UpdateUserAddressCommand { Id = otherId, UserId = other.Id, Name = "Admin correction" }, ct)).IsSuccess);
        Assert.True((await commands.Handle(NewAddress(other.Id), ct)).IsSuccess);
        Assert.True((await commands.Handle(new SetDefaultUserAddressCommand { Id = otherId }, ct)).IsForbidden);
        var otherSession = RefreshToken.Create("other-" + suffix, "fixture", DateTime.UtcNow.AddMinutes(10),
            DateTime.UtcNow.AddDays(1), other.Id, "127.0.0.1", "fixture", other.Id);
        db.RefreshTokens.Add(otherSession);
        await db.SaveChangesAsync(ct);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ChangeUserPasswordByAdminCommand(other.Id, "reset-password"), ct)).IsSuccess);
        Assert.True(otherSession.IsRevoked);
        Assert.Null(otherSession.ReplacedByToken);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ChangeUserPasswordByAdminCommand(superior.Id, "reset-password"), ct)).IsForbidden);
        Assert.True((await identity.Handle(new global::SetUserRoleCommand { UserId = other.Id, RoleId = superRole.Id }, ct)).IsForbidden);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.ActiveUserCommand { Id = superior.Id, IsActive = false }, ct)).IsForbidden);
        Assert.True((await identity.Handle(new Application.Commands.IdentityManagerCommands.DeleteUserCommand { Id = superior.Id }, ct)).IsForbidden);
        Assert.Equal(admin.Id, otherAddress.UpdatedBy);

        // A public supplier remains discoverable without exposing its account credentials/contact fields.
        var category = Category.Create("account-" + suffix, "", "account-" + suffix, "", false, true, null, 0, "account-" + suffix);
        var brand = Brand.Create("account-" + suffix, "", 0, "account-" + suffix);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        await db.SaveChangesAsync(ct);
        var product = Product.Create("account-" + suffix, "", category.Id, brand.Id, 0, "account-" + suffix);
        db.Products.Add(product);
        await db.SaveChangesAsync(ct);
        var offer = ProductOffers.Create(product.Id, other.Id, 100m, 1, admin.Id);
        db.ProductOffers.Add(offer);
        await db.SaveChangesAsync(ct);
        SignIn(null);
        var supplier = (await queries.Handle(new GetUserByIdQuery { IdOrSlug = other.Slug }, ct)).Data;
        Assert.NotNull(supplier);
        Assert.Equal(other.Id, supplier.Id);
        Assert.Equal("", supplier.Email);
        Assert.Equal("", supplier.PhoneNumber);
        Assert.Contains((await queries.Handle(new GetAllUsersSlugsQuery(), ct)).Data, x => x.Id == other.Id);
        var supplierList = await new ProductOfferQueryHandler(offers, null!).Handle(
            new GetSuppliersByCategoryIdQuery { CategoryId = category.Id }, ct);
        var publicRow = Assert.Single(supplierList.Data.Records);
        Assert.Equal(other.Id, publicRow.Id);
        Assert.Equal("", publicRow.Email);
        Assert.Equal("", publicRow.PhoneNumber);
        Assert.DoesNotContain((await queries.Handle(new GetAllUsersSlugsQuery(), ct)).Data, x => x.Id == owner.Id);
        db.ChangeTracker.Clear();
        var persisted = await db.Addresses.AsNoTracking().SingleAsync(a => a.Id == otherId, ct);
        Assert.Equal(other.Id, persisted.UserId);
        Assert.Equal("Admin correction", persisted.Name);
        Assert.True(persisted.IsActive);
        Assert.False(persisted.IsDeleted);
        Assert.True((await db.Addresses.AsNoTracking().SingleAsync(a => a.Id == newId, ct)).IsDeleted);
    }



    [Fact]
    public async Task Private_account_http_routes_reject_anonymous_and_customer_admin_calls()
    {
        const string key = "account-authorization-test-signing-key-long-enough-for-hmac-sha-512!!";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(global::AddressController).Assembly);
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
                ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.Zero,
                ValidIssuer = "account-test", ValidAudience = "account-test",
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
            };
        });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var http = app.GetTestClient();
        // No mediator is registered: every denied route must be stopped before action dispatch.
        var routes = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Get, "/api/address"),
            (HttpMethod.Get, "/api/address/1"),
            (HttpMethod.Get, "/api/address/ByUserId/1"),
            (HttpMethod.Get, "/api/address/ByUser"),
            (HttpMethod.Get, "/api/address/default"),
            (HttpMethod.Post, "/api/address"),
            (HttpMethod.Put, "/api/address"),
            (HttpMethod.Put, "/api/address/active"),
            (HttpMethod.Put, "/api/address/set-default"),
            (HttpMethod.Delete, "/api/address/1"),
            (HttpMethod.Get, "/api/users"),
            (HttpMethod.Get, "/api/users/selectOption"),
            (HttpMethod.Put, "/api/users/profile"),
            (HttpMethod.Put, "/api/users/active"),
            (HttpMethod.Delete, "/api/users/1"),
            (HttpMethod.Put, "/api/identity/changepassword"),
            (HttpMethod.Put, "/api/identity/changepasswordbyadmin"),
            (HttpMethod.Put, "/api/identity/role"),
            (HttpMethod.Put, "/api/identity/active"),
            (HttpMethod.Delete, "/api/identity/1")
        };
        foreach (var route in routes)
        {
            using var request = new HttpRequestMessage(route.Method, route.Path);
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = key, ["Jwt:Issuer"] = "account-test", ["Jwt:Audience"] = "account-test"
        }).Build();
        var token = new JwtService(config).GenerateToken(
        [
            new Claim(ClaimTypes.NameIdentifier, "7"),
            new Claim(ClaimTypes.Name, "Fixture"),
            new Claim(ClaimTypes.Email, "fixture@example.test"),
            new Claim(ClaimTypes.Role, "Customer")
        ]);
        foreach (var route in routes.Where(r =>
            r.Path is "/api/address" && r.Method == HttpMethod.Get ||
            r.Path is "/api/users" or "/api/users/selectOption" or "/api/users/active" or "/api/users/1" or
                "/api/identity/changepasswordbyadmin" or "/api/identity/role" or "/api/identity/active" or "/api/identity/1"))
        {
            using var request = new HttpRequestMessage(route.Method, route.Path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

}
