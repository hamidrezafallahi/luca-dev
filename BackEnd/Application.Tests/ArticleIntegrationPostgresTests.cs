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

        // 11A: owner-only status lookup, using the existing immutable receipt.
        var ownedStatus = await handler.Handle(new GetOwnedArticleStatus("studio-a", id), ct);
        Assert.Equal(200, ownedStatus.StatusCode);
        Assert.Equal("draft", JsonSerializer.SerializeToElement(ownedStatus.Payload).GetProperty("status").GetString());
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleStatus("studio-b", id), ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleStatus("studio-a", ordinary.Id), ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleStatus("studio-a", int.MaxValue), ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(new GetOwnedArticleStatus("studio-a", 0), ct)).StatusCode);
        // 11A.2: real relational discovery, including a foreign workload with the same author.
        async Task<Blog> SeedDiscovery(string client, string label)
        {
            var source = ArticleIntegrationTests.Draft(label + "-" + suffix);
            var draft = ArticleValidation.NormalizeDraft(source with
            {
                Translations = new ArticleTranslations(source.Translations!.Fa! with { Title = "Title fixture " + label + " " + suffix },
                    new ArticleLocalized("English fixture " + label, "Intro", "<p>English body</p>", "Conclusion", "Excerpt", "Description", "keyword"))
            });
            var seeded = ArticleValidation.ToBlog(draft, author.Id);
            db.Blogs.Add(seeded);
            await db.SaveChangesAsync();
            db.ArticleIntegrationLinks.Add(ArticleIntegrationLink.Create(client, draft.ContentId!, draft.Revision,
                draft.IntentId!, draft.ContentHash!, ArticleValidation.Snapshot(seeded), ArticleValidation.Digest(draft),
                "draft-" + label + "-" + suffix, seeded.Id, DateTime.UtcNow));
            await db.SaveChangesAsync();
            return seeded;
        }
        var secondOwned = await SeedDiscovery("studio-a", "second");
        var foreign = await SeedDiscovery("studio-b", "foreign");
        async Task<JsonElement> Discovery(string client, string? q = null, string? status = null, int? after = null, int? size = null)
        {
            var outcome = await handler.Handle(new DiscoverOwnedArticles(client, q, status, after, size), ct);
            Assert.Equal(200, outcome.StatusCode);
            return JsonSerializer.SerializeToElement(outcome.Payload);
        }
        var firstPage = await Discovery("studio-a", suffix.ToUpperInvariant(), "draft", null, 1);
        Assert.Equal(id, Assert.Single(firstPage.GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        Assert.True(firstPage.GetProperty("has_more").GetBoolean());
        var next = firstPage.GetProperty("next_after_article_id").GetInt32();
        Assert.Equal(id, next);
        var secondPage = await Discovery("studio-a", suffix, "draft", next, 1);
        Assert.Equal(secondOwned.Id, Assert.Single(secondPage.GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        Assert.False(secondPage.GetProperty("has_more").GetBoolean());
        Assert.Equal(JsonValueKind.Null, secondPage.GetProperty("next_after_article_id").ValueKind);
        var emptyFiltered = await Discovery("studio-a", suffix, "published", null, 1);
        Assert.Empty(emptyFiltered.GetProperty("items").EnumerateArray());
        Assert.True(emptyFiltered.GetProperty("has_more").GetBoolean());
        Assert.Equal(id, emptyFiltered.GetProperty("next_after_article_id").GetInt32());
        var ownerList = await Discovery("studio-a", null, null, id - 1, 20);
        Assert.Contains(ownerList.GetProperty("items").EnumerateArray(), x => x.GetProperty("article_id").GetInt32() == id);
        Assert.DoesNotContain(ownerList.GetProperty("items").EnumerateArray(), x => x.GetProperty("article_id").GetInt32() == foreign.Id ||
            x.GetProperty("article_id").GetInt32() == ordinary.Id);
        var otherList = await Discovery("studio-b", suffix);
        Assert.Equal(foreign.Id, Assert.Single(otherList.GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        Assert.Empty((await Discovery("studio-a", "%_")).GetProperty("items").EnumerateArray());
        var titleMatch = await Discovery("studio-a", "Title fixture second " + suffix);
        Assert.Equal(secondOwned.Id, Assert.Single(titleMatch.GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        var contentMatch = await Discovery("studio-a", "content-second-" + suffix);
        Assert.Equal(secondOwned.Id, Assert.Single(contentMatch.GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        var englishDetails = JsonSerializer.SerializeToElement(
            (await handler.Handle(new GetOwnedArticleDetails("studio-a", secondOwned.Id, "en"), ct)).Payload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(englishDetails.GetProperty("content_available").GetBoolean());
        Assert.Equal("<p>English body</p>", englishDetails.GetProperty("content").GetProperty("body").GetString());
        Assert.Equal(422, (await handler.Handle(new DiscoverOwnedArticles("studio-a", null, null, null, 21), ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(new DiscoverOwnedArticles("studio-a", null, "invalid", null, 1), ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(new DiscoverOwnedArticles("studio-a", new string('x', 129), null, null, 1), ct)).StatusCode);
        var detail = await handler.Handle(new GetOwnedArticleDetails("studio-a", id, null), ct);
        Assert.Equal(200, detail.StatusCode);
        var detailJson = JsonSerializer.SerializeToElement(detail.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(detailJson.GetProperty("content_available").GetBoolean());
        Assert.Equal(ArticleValidation.NormalizeDraft(input).Translations!.Fa!.Body, detailJson.GetProperty("content").GetProperty("body").GetString());
        var noEnglish = await handler.Handle(new GetOwnedArticleDetails("studio-a", id, "en"), ct);
        Assert.Equal("locale_unavailable", JsonSerializer.SerializeToElement(noEnglish.Payload).GetProperty("content_reason").GetString());
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleDetails("studio-a", foreign.Id, "fa"), ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleDetails("studio-a", ordinary.Id, "fa"), ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleDetails("studio-a", int.MaxValue, "fa"), ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(new GetOwnedArticleDetails("studio-a", id, "xx"), ct)).StatusCode);

        // A legacy edit larger than the import limit must not be loaded or returned as original content.
        secondOwned.Update(admin.Id, contentFa: new string('x', 60001));
        await db.SaveChangesAsync();
        Assert.Equal(422, (await handler.Handle(new GetOwnedArticleDetails("studio-a", secondOwned.Id, "fa"), ct)).StatusCode);
        var oversizedList = await Discovery("studio-a", suffix, "changed", id, 1);
        Assert.Equal(secondOwned.Id, Assert.Single(oversizedList.GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        var deleted = await SeedDiscovery("studio-a", "deleted");
        deleted.Delete(admin.Id);
        await db.SaveChangesAsync();
        var deletedList = await Discovery("studio-a", "content-deleted-" + suffix, "changed");
        var deletedItem = Assert.Single(deletedList.GetProperty("items").EnumerateArray());
        Assert.Equal(deleted.Id, deletedItem.GetProperty("article_id").GetInt32());
        Assert.Equal(JsonValueKind.Null, deletedItem.GetProperty("title_fa").ValueKind);
        Assert.Equal(JsonValueKind.Null, deletedItem.GetProperty("slug").ValueKind);
        Assert.Empty((await Discovery("studio-a", "Title fixture deleted " + suffix)).GetProperty("items").EnumerateArray());
        var deletedDetails = JsonSerializer.SerializeToElement(
            (await handler.Handle(new GetOwnedArticleDetails("studio-a", deleted.Id, "fa"), ct)).Payload);
        Assert.False(deletedDetails.GetProperty("content_available").GetBoolean());
        Assert.Equal(JsonValueKind.Null, deletedDetails.GetProperty("content").ValueKind);
        Assert.Equal("changed", deletedDetails.GetProperty("receipt").GetProperty("status").GetString());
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
        var editedDetails = JsonSerializer.SerializeToElement((await handler.Handle(new GetOwnedArticleDetails("studio-a", id, "fa"), ct)).Payload);
        Assert.False(editedDetails.GetProperty("content_available").GetBoolean());
        Assert.Equal(JsonValueKind.Null, editedDetails.GetProperty("content").ValueKind);
        Assert.Equal("snapshot_changed", editedDetails.GetProperty("content_reason").GetString());
        Assert.Equal(id, Assert.Single((await Discovery("studio-a", suffix, "changed", null, 1)).GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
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
        Assert.Equal(id, Assert.Single((await Discovery("studio-a", suffix, "published", null, 1)).GetProperty("items").EnumerateArray()).GetProperty("article_id").GetInt32());
        Assert.Equal("published", JsonSerializer.SerializeToElement((await handler.Handle(new GetOwnedArticleStatus("studio-a", id), ct)).Payload).GetProperty("status").GetString());
        Assert.Equal(404, (await handler.Handle(new GetArticleOperation("studio-b", publish.Key), ct)).StatusCode);
        var audit = await db.ArticleIntegrationLinks.SingleAsync(x => x.BlogId == id);
        Assert.Equal("studio-a", audit.ClientId);
        Assert.Equal(admin.Id, audit.ApprovedBy);
        Assert.NotNull(audit.PublishedAt);

        // 11A.3: retain the published original and create a separately owned,
        // immutable successor with its own operation key and no approval.
        var successor = input with { Revision = 2, Slug = "successor-" + suffix,
            IntentId = "successor-" + suffix, ContentHash = new string('c', 64),
            Translations = new ArticleTranslations(input.Translations!.Fa! with { Title = "Revised title " + suffix }, input.Translations.En) };
        var revise = new CreateOwnedArticleRevision("studio-a", "revision-" + suffix, id, 1,
            revision.SnapshotHash!, successor);
        Assert.Equal(403, (await handler.Handle(revise, ct)).StatusCode);
        config["ServiceIdentity:WorkloadMcpClients:studio-a"] = "true";
        config["ContentIntegration:ExtendedMcpRevisionClients:studio-a"] = "true";
        config["ServiceIdentity:WorkloadMcpClients:studio-b"] = "true";
        config["ContentIntegration:ExtendedMcpRevisionClients:studio-b"] = "true";
        Assert.Equal(404, (await handler.Handle(revise with { ClientId = "studio-b" }, ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(revise with { BaseArticleId = ordinary.Id }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(revise with { BaseSnapshotHash = new string('f', 64) }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(revise with { Input = successor with { ContentId = "other" } }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(revise with { Input = successor with { IntentId = input.IntentId } }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(revise with { Input = successor with { Revision = 3 } }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(revise with { Input = successor with { Slug = input.Slug } }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(revise with { Input = successor with
        {
            Translations = new ArticleTranslations(successor.Translations!.Fa! with { Body = "<script>alert(1)</script>" }, null)
        } }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(new CreateArticleDraft("studio-a", "revision-bypass-" + suffix, successor), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new CreateArticleDraft("studio-a", "draft-bypass-" + suffix, successor), ct)).StatusCode);

        // Independent connections race on the same logical next revision with different keys.
        await using var revisionDbA = new AppDbContext(options);
        await using var revisionDbB = new AppDbContext(options);
        var rival = revise with { Key = "revision-rival-" + suffix, Input = successor with { Slug = "rival-" + suffix } };
        var revisionOutcomes = await Task.WhenAll(Handler(revisionDbA).Handle(revise, ct), Handler(revisionDbB).Handle(rival, ct));
        Assert.Single(revisionOutcomes.Where(x => x.StatusCode == 201));
        Assert.Single(revisionOutcomes.Where(x => x.StatusCode == 409));
        var winner = revisionOutcomes[0].StatusCode == 201 ? revise : rival;
        var winnerOutcome = Assert.Single(revisionOutcomes.Where(x => x.StatusCode == 201));
        var winnerReceipt = JsonSerializer.SerializeToElement(winnerOutcome.Payload);
        var newId = int.Parse(winnerReceipt.GetProperty("id").GetString()!);
        Assert.NotEqual(id, newId);
        Assert.Equal("draft", winnerReceipt.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, winnerReceipt.GetProperty("external_approval_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, winnerReceipt.GetProperty("publish_key").ValueKind);
        Assert.Equal(JsonValueKind.Null, winnerReceipt.GetProperty("approved_until").ValueKind);
        Assert.Equal(200, (await handler.Handle(winner, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(winner with { BaseSnapshotHash = new string('f', 64) }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(revise with { Key = "revision-stale-" + suffix }, ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(new GetArticleOperation("studio-b", winner.Key), ct)).StatusCode);
        Assert.Equal(200, (await handler.Handle(new GetArticleOperation("studio-a", winner.Key), ct)).StatusCode);
        Assert.True(await db.Blogs.AsNoTracking().Where(x => x.Id == id).Select(x => x.IsActive).SingleAsync(ct));
        Assert.False(await db.Blogs.AsNoTracking().Where(x => x.Id == newId).Select(x => x.IsActive).SingleAsync(ct));
        Assert.Equal(input.Slug, await db.Blogs.AsNoTracking().Where(x => x.Id == id).Select(x => x.Slug).SingleAsync(ct));
        Assert.Equal(oldTitle, await db.Blogs.AsNoTracking().Where(x => x.Id == id).Select(x => x.TitleFa).SingleAsync(ct));
        Assert.Equal("Revised title " + suffix, await db.Blogs.AsNoTracking().Where(x => x.Id == newId).Select(x => x.TitleFa).SingleAsync(ct));
        Assert.True((await legacy.Handle(new ActiveBlogCommand { Id = newId, IsActive = true }, ct)).IsForbidden);
        var newLink = await db.ArticleIntegrationLinks.AsNoTracking().SingleAsync(x => x.BlogId == newId, ct);
        Assert.Null(newLink.ApprovedBy);
        Assert.Null(newLink.ApprovalSignatureHash);
        Assert.Equal(2, await db.ArticleIntegrationLinks.CountAsync(x => x.ClientId == "studio-a" && x.ExternalId == input.ContentId, ct));
        var newRevision = new ArticleRevisionInput(2, successor.ContentHash, newLink.SnapshotHash, successor.IntentId, "studio-a");
        Assert.Equal(409, (await handler.Handle(new PublishArticleDraft("studio-a", "publish-new-" + suffix, newId, revision), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new PublishArticleDraft("studio-a", "publish-new-" + suffix, newId, newRevision), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new ApproveArticleDraft(admin.Id, newId, newRevision), ct)).StatusCode);
        Assert.Equal(200, (await handler.Handle(publish, ct)).StatusCode); // historical replay is unchanged
        // A managed draft can itself be revised; changing its snapshot cannot
        // silently become the next base.
        var third = winner.Input with { Revision = 3, Slug = "third-revision-" + suffix,
            IntentId = "third-revision-" + suffix };
        var thirdCommand = new CreateOwnedArticleRevision("studio-a", "revision-third-" + suffix, newId, 2,
            newLink.SnapshotHash, third);
        Assert.Equal(201, (await handler.Handle(thirdCommand, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(thirdCommand with { Key = "revision-stale-third-" + suffix }, ct)).StatusCode);
        config["ContentIntegration:ExtendedMcpRevisionClients:studio-a"] = null;
        config["ServiceIdentity:WorkloadMcpClients:studio-a"] = null;
        Assert.Equal(200, (await handler.Handle(new GetArticleOperation("studio-a", winner.Key), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new PublishArticleDraft("studio-a", "publish-new-" + suffix, newId, newRevision), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new CreateArticleDraft("studio-a", "draft-bypass2-" + suffix,
            successor with { Revision = 4, Slug = "fourth-bypass-" + suffix }), ct)).StatusCode);

        // Independent source draft with an existing admin approval. Opt-in after
        // approval, create a successor, then remove opt-in: old approval stays
        // recorded but cannot activate a superseded draft via any legacy path.
        var draftBaseInput = ArticleIntegrationTests.Draft("approved-base-" + suffix);
        var draftBase = await handler.Handle(new CreateArticleDraft("studio-a", "draft-base-" + suffix, draftBaseInput), ct);
        Assert.Equal(201, draftBase.StatusCode);
        var draftBaseReceipt = JsonSerializer.SerializeToElement(draftBase.Payload);
        var draftBaseId = int.Parse(draftBaseReceipt.GetProperty("id").GetString()!);
        var draftBaseRev = new ArticleRevisionInput(1, draftBaseInput.ContentHash,
            draftBaseReceipt.GetProperty("snapshot_hash").GetString(), draftBaseInput.IntentId, "studio-a");
        Assert.Equal(200, (await handler.Handle(new ApproveArticleDraft(admin.Id, draftBaseId, draftBaseRev), ct)).StatusCode);
        config["ServiceIdentity:WorkloadMcpClients:studio-a"] = "true";
        config["ContentIntegration:ExtendedMcpRevisionClients:studio-a"] = "true";
        var nextDraftInput = draftBaseInput with { Revision = 2, Slug = "approved-next-" + suffix, IntentId = "approved-next-" + suffix };
        var approvedNext = new CreateOwnedArticleRevision("studio-a", "revision-approved-" + suffix, draftBaseId, 1,
            draftBaseRev.SnapshotHash!, nextDraftInput);
        Assert.Equal(201, (await handler.Handle(approvedNext, ct)).StatusCode);
        config["ContentIntegration:ExtendedMcpRevisionClients:studio-a"] = null;
        config["ServiceIdentity:WorkloadMcpClients:studio-a"] = null;
        Assert.Equal(409, (await handler.Handle(new PublishArticleDraft("studio-a", "publish-approved-base-" + suffix, draftBaseId, draftBaseRev), ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(new ApproveArticleDraft(admin.Id, draftBaseId, draftBaseRev), ct)).StatusCode);
        Assert.False(await db.Blogs.AsNoTracking().Where(x => x.Id == draftBaseId).Select(x => x.IsActive).SingleAsync(ct));

        // An external human unpublish is reported as changed, not a second successful publication.
        Assert.True((await legacy.Handle(new ActiveBlogCommand { Id = id, IsActive = false }, ct)).IsSuccess);
        Assert.False(blog.IsActive);
        Assert.True((await legacy.Handle(new ActiveBlogCommand { Id = id, IsActive = true }, ct)).IsForbidden);
        var changed = JsonSerializer.SerializeToElement((await handler.Handle(new GetArticleOperation("studio-a", publish.Key), ct)).Payload);
        Assert.Equal("changed", changed.GetProperty("status").GetString());
        Assert.Equal("changed", JsonSerializer.SerializeToElement((await handler.Handle(new GetOwnedArticleStatus("studio-a", id), ct)).Payload).GetProperty("status").GetString());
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

    private sealed class FailSecondLifecycleSave(IArticleIntegrationStore inner) : IArticleIntegrationStore
    {
        private int saves;
        public IQueryable<Blog> Blogs => inner.Blogs;
        public IQueryable<User> Users => inner.Users;
        public IQueryable<BlogTag> BlogTags => inner.BlogTags;
        public IQueryable<Tag> Tags => inner.Tags;
        public IQueryable<ArticleIntegrationMedia> Media => inner.Media;
        public Task<bool> IsAssetManagedAsync(int blogId, CancellationToken ct) => inner.IsAssetManagedAsync(blogId, ct);
        public void Add(BlogTag tag) => inner.Add(tag);
        public void Add(ArticleIntegrationMedia media) => inner.Add(media);
        public IQueryable<ArticleIntegrationLink> Links => inner.Links;
        public void Add(Blog blog) => inner.Add(blog);
        public void Add(ArticleIntegrationLink link) => inner.Add(link);
        public Task<ArticleOutcome> WriteAsync(Func<Task<ArticleOutcome>> operation, CancellationToken ct) =>
            inner.WriteAsync(operation, ct);
        public async Task SaveAsync(CancellationToken ct)
        {
            if (++saves == 2) throw new InvalidOperationException("Synthetic failure after first lifecycle save.");
            await inner.SaveAsync(ct);
        }
    }

    [ArticleIntegrationPostgresFact]
    public async Task Lifecycle_replacement_preserves_public_slug_and_requires_exact_new_approval()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        await using var db = new AppDbContext(options);
        var suffix = Guid.NewGuid().ToString("N");
        var client = "life-" + suffix;
        var other = "other-" + suffix;
        var author = User.Create("Lifecycle Author", "life-" + suffix + "@example.test", "09000000003", "");
        author.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "ContentEditor"), 0);
        author.ChangePassword("test-only-not-a-real-password-hash", 0);
        author.SetSlug("life-" + suffix, 0);
        db.Users.Add(author);
        await db.SaveChangesAsync();
        using var rsa = RSA.Create(2048);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ContentIntegration:Enabled"] = "true",
            ["ContentIntegration:PublishEnabled"] = "true",
            ["ContentIntegration:DelegatedApprovalEnabled"] = "true",
            ["ContentIntegration:PublicBaseUrl"] = "https://example.test/",
            ["ServiceIdentity:Issuer"] = "https://api.example.test/api/service-identity/",
            [$"ContentIntegration:Authors:{client}"] = author.Id.ToString(),
            [$"ServiceIdentity:WorkloadMcpClients:{client}"] = "true",
            [$"ServiceIdentity:WorkloadMcpClients:{other}"] = "true",
            [$"ContentIntegration:ExtendedMcpRevisionClients:{client}"] = "true",
            [$"ContentIntegration:ExtendedMcpLifecycleClients:{other}"] = "true",
            [$"ContentIntegration:ApprovalAuthorities:{client}:KeyId"] = "fixture-key",
            [$"ContentIntegration:ApprovalAuthorities:{client}:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem()
        }).Build();
        ArticleCapabilityHandler Handler(AppDbContext context) => new(new ArticleIntegrationStore(context),
            new BlogContentQualityService(new BlogRepository(context)), config,
            new OnlineShop.Infrastructure.Services.ArticleMediaCodec());
        var handler = Handler(db);
        var ct = CancellationToken.None;
        const string audience = "https://api.example.test/mcp/service";
        JsonElement Payload(ArticleOutcome result) => JsonSerializer.SerializeToElement(result.Payload);
        int Id(ArticleOutcome result) => int.Parse(Payload(result).GetProperty("id").GetString()!);
        ArticleRevisionInput Revision(ArticleIntegrationLink link) =>
            new(link.Revision, link.ContentHash, link.SnapshotHash, link.IntentId, client);
        async Task<ArticleIntegrationLink> Link(int id) => await db.ArticleIntegrationLinks.AsNoTracking().Include(x => x.Blog)
            .SingleAsync(x => x.BlogId == id, ct);
        SignedArticleApproval Approval(ArticleIntegrationLink link, string label)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return new("fixture-key", label + "-" + suffix, "human-fixture", 1,
                link.ImportedBlogVersion!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), now, now + 90, null);
        }
        SignedArticleApproval Sign(SignedArticleApproval approval, byte[] message) =>
            approval with { Signature = Convert.ToBase64String(rsa.SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) };
        SignedArticleApproval SignLifecycle(ArticleIntegrationLink target, string key, ArticleIntegrationLink? live, string url, string label)
        {
            var approval = Approval(target, label);
            return Sign(approval, ArticleApprovalAuthority.LifecycleMessage(audience, target, key, approval, url, live));
        }
        string Version(ArticleIntegrationLink link) => ArticleApprovalAuthority.BlogVersion(link.Blog).ToString(System.Globalization.CultureInfo.InvariantCulture);

        var input = ArticleIntegrationTests.Draft(suffix);
        var baseDraft = await handler.Handle(new CreateArticleDraft(client, "draft-" + suffix, input), ct);
        Assert.Equal(201, baseDraft.StatusCode);
        var original = await Link(Id(baseDraft));
        var oldKey = "publish-" + suffix;
        var originalUrl = "https://example.test/fa/blog/" + input.Slug;
        var oldApproval = Approval(original, "original-approval");
        oldApproval = Sign(oldApproval, ArticleApprovalAuthority.Message(audience, original, oldKey, oldApproval, originalUrl));
        var oldPublish = new PublishArticleDraft(client, oldKey, original.BlogId, Revision(original) with { Approval = oldApproval });
        Assert.Equal(200, (await handler.Handle(oldPublish, ct)).StatusCode);
        original = await Link(original.BlogId);

        var nextInput = input with { Revision = 2, Slug = "next-" + suffix, IntentId = "next-" + suffix,
            ContentHash = new string('b',64),
            Translations = new ArticleTranslations(input.Translations!.Fa! with { Title = "Revised " + suffix }, null) };
        var nextDraft = await handler.Handle(new CreateOwnedArticleRevision(client, "revision-" + suffix,
            original.BlogId, 1, original.SnapshotHash, nextInput), ct);
        Assert.Equal(201, nextDraft.StatusCode);
        var target = await Link(Id(nextDraft));
        Assert.Equal(403, (await handler.Handle(new PreviewOwnedArticlePublication(client, target.BlogId), ct)).StatusCode);
        config[$"ContentIntegration:ExtendedMcpLifecycleClients:{client}"] = "true";
        Assert.Equal(404, (await handler.Handle(new PreviewOwnedArticlePublication(other, target.BlogId), ct)).StatusCode);
        var preview = await handler.Handle(new PreviewOwnedArticlePublication(client, target.BlogId), ct);
        Assert.Equal(200, preview.StatusCode);
        Assert.Equal(originalUrl, Payload(preview).GetProperty("destination").GetString());
        Assert.Equal(original.BlogId, Payload(preview).GetProperty("replaced_article_id").GetInt32());
        Assert.Equal(Version(original), Payload(preview).GetProperty("live_version").GetString());
        var replacementKey = "replace-" + suffix;
        var replace = new PublishOwnedArticleRevision(client, replacementKey, target.BlogId, Revision(target),
            original.BlogId, original.SnapshotHash, Version(original));
        Assert.Equal(403, (await handler.Handle(replace, ct)).StatusCode);
        var signed = SignLifecycle(target, replacementKey, original, originalUrl, "replace-approval");
        replace = replace with { Input = replace.Input with { Approval = signed } };
        Assert.Equal(409, (await handler.Handle(replace with { LiveVersion = "1" }, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(replace with { ReplacedArticleId = null, LiveSnapshotHash = null, LiveVersion = null }, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(replace with { Input = replace.Input with { Approval = oldApproval } }, ct)).StatusCode);
        var oldProtocol = Approval(target, "old-protocol");
        oldProtocol = Sign(oldProtocol, ArticleApprovalAuthority.Message(audience, target, replacementKey, oldProtocol, originalUrl));
        Assert.Equal(403, (await handler.Handle(replace with { Input = replace.Input with { Approval = oldProtocol } }, ct)).StatusCode);
        config["ContentIntegration:PublicBaseUrl"] = "https://changed.example.test/";
        Assert.Equal(403, (await handler.Handle(replace, ct)).StatusCode);
        config["ContentIntegration:PublicBaseUrl"] = "https://example.test/";
        Assert.True((await Link(original.BlogId)).Blog.IsActive);
        Assert.False((await Link(target.BlogId)).Blog.IsActive);
        Assert.Null((await Link(target.BlogId)).PublishKey);
        Assert.Null((await Link(original.BlogId)).SupersededByArticleId);

        // Force a failure after the first real SaveChanges (the old slug has
        // been released inside the transaction). Disposal must roll back BOTH
        // the retirement and the new approval evidence.
        await using (var rollbackDb = new AppDbContext(options))
        {
            var failing = new ArticleCapabilityHandler(new FailSecondLifecycleSave(new ArticleIntegrationStore(rollbackDb)),
                new BlogContentQualityService(new BlogRepository(rollbackDb)), config);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Handle(replace, ct));
        }
        Assert.True((await Link(original.BlogId)).Blog.IsActive);
        Assert.Equal(input.Slug, (await Link(original.BlogId)).Blog.Slug);
        Assert.Null((await Link(original.BlogId)).SupersededByArticleId);
        Assert.False((await Link(target.BlogId)).Blog.IsActive);
        Assert.Null((await Link(target.BlogId)).ExternalApprovalId);
        Assert.Null((await Link(target.BlogId)).LifecycleRequestHash);
        Assert.Equal(404, (await handler.Handle(new GetArticleOperation(client, replacementKey), ct)).StatusCode);

        // Competing separately signed operations: one replacement only.
        await using var dbA = new AppDbContext(options);
        await using var dbB = new AppDbContext(options);
        var rivalKey = "replace-rival-" + suffix;
        var rival = replace with { Key = rivalKey, Input = replace.Input with
            { Approval = SignLifecycle(target, rivalKey, original, originalUrl, "rival-approval") } };
        var results = await Task.WhenAll(Handler(dbA).Handle(replace, ct), Handler(dbB).Handle(rival, ct));
        Assert.Single(results.Where(x => x.StatusCode == 200));
        Assert.Single(results.Where(x => x.StatusCode == 409));
        var winner = results[0].StatusCode == 200 ? replace : rival;
        db.ChangeTracker.Clear();
        var retired = await Link(original.BlogId);
        var published = await Link(target.BlogId);
        Assert.False(retired.Blog.IsActive);
        Assert.True(published.Blog.IsActive);
        Assert.Equal(target.BlogId, retired.SupersededByArticleId);
        Assert.Equal(original.BlogId, published.ReplacedArticleId);
        Assert.Equal(input.Slug, published.Blog.Slug);
        Assert.NotEqual(input.Slug, retired.Blog.Slug);
        Assert.True(ArticleValidation.SnapshotMatches(retired));
        Assert.True(ArticleValidation.SnapshotMatches(published));
        Assert.Equal(original.SnapshotHash, retired.SnapshotHash);
        Assert.Equal(target.SnapshotHash, published.SnapshotHash);
        Assert.Equal(originalUrl, Payload(await handler.Handle(new GetArticleOperation(client, winner.Key), ct)).GetProperty("url").GetString());
        Assert.Equal("changed", Payload(await handler.Handle(new GetArticleOperation(client, oldKey), ct)).GetProperty("status").GetString());
        Assert.Equal(200, (await handler.Handle(winner, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(winner with { LiveVersion = "1" }, ct)).StatusCode);
        Assert.Equal(404, (await handler.Handle(new GetArticleOperation(other, winner.Key), ct)).StatusCode);

        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var queries = new BlogQueryHandler(new BlogRepository(db), null!, http);
        var publicArticle = await queries.Handle(new GetBlogBySlugQuery { Slug = input.Slug! }, ct);
        Assert.True(publicArticle.IsSuccess);
        Assert.Equal(target.BlogId, publicArticle.Data!.Id);
        Assert.Equal("Revised " + suffix, publicArticle.Data.TitleFa);
        Assert.False((await queries.Handle(new GetBlogBySlugQuery { Slug = retired.Blog.Slug }, ct)).IsSuccess);

        // A second replacement keeps the same canonical URL and verifies the
        // earlier remapped snapshot without changing either immutable receipt.
        var thirdInput = nextInput with { Revision = 3, Slug = "third-" + suffix, IntentId = "third-" + suffix };
        var thirdDraft = await handler.Handle(new CreateOwnedArticleRevision(client, "revision-third-" + suffix,
            published.BlogId, published.Revision, published.SnapshotHash, thirdInput), ct);
        Assert.Equal(201, thirdDraft.StatusCode);
        var thirdTarget = await Link(Id(thirdDraft));
        var thirdKey = "replace-third-" + suffix;
        var thirdSigned = SignLifecycle(thirdTarget, thirdKey, published, originalUrl, "third-approval");
        var thirdPublish = new PublishOwnedArticleRevision(client, thirdKey, thirdTarget.BlogId,
            Revision(thirdTarget) with { Approval = thirdSigned }, published.BlogId, published.SnapshotHash, Version(published));
        Assert.Equal(200, (await handler.Handle(thirdPublish, ct)).StatusCode);
        Assert.True(ArticleValidation.SnapshotMatches(await Link(published.BlogId)));
        Assert.True(ArticleValidation.SnapshotMatches(await Link(thirdTarget.BlogId)));
        Assert.Equal(input.Slug, (await Link(thirdTarget.BlogId)).Blog.Slug);
        Assert.False((await Link(published.BlogId)).Blog.IsActive);
        Assert.Equal("changed", Payload(await handler.Handle(new GetArticleOperation(client, winner.Key), ct)).GetProperty("status").GetString());
        Assert.Equal(originalUrl, Payload(await handler.Handle(new GetArticleOperation(client, thirdKey), ct)).GetProperty("url").GetString());

        // First publication of a managed revision with no previous live version.
        var initialInput = ArticleIntegrationTests.Draft("initial-" + suffix);
        var initial = await handler.Handle(new CreateArticleDraft(client, "draft-initial-" + suffix, initialInput), ct);
        Assert.Equal(201, initial.StatusCode);
        var initialLink = await Link(Id(initial));
        var firstInput = initialInput with { Revision = 2, Slug = "first-" + suffix, IntentId = "first-" + suffix };
        var firstDraft = await handler.Handle(new CreateOwnedArticleRevision(client, "revision-first-" + suffix,
            initialLink.BlogId, 1, initialLink.SnapshotHash, firstInput), ct);
        Assert.Equal(201, firstDraft.StatusCode);
        var firstTarget = await Link(Id(firstDraft));
        var firstPreview = await handler.Handle(new PreviewOwnedArticlePublication(client, firstTarget.BlogId), ct);
        Assert.Equal(200, firstPreview.StatusCode);
        Assert.Equal(JsonValueKind.Null, Payload(firstPreview).GetProperty("replaced_article_id").ValueKind);
        var firstKey = "replace-first-" + suffix;
        var firstUrl = "https://example.test/fa/blog/" + firstInput.Slug;
        var firstSigned = SignLifecycle(firstTarget, firstKey, null, firstUrl, "first-approval");
        var firstPublish = new PublishOwnedArticleRevision(client, firstKey, firstTarget.BlogId,
            Revision(firstTarget) with { Approval = firstSigned }, null, null, null);
        Assert.Equal(200, (await handler.Handle(firstPublish, ct)).StatusCode);
        Assert.False((await Link(initialLink.BlogId)).Blog.IsActive);
        Assert.True((await Link(firstTarget.BlogId)).Blog.IsActive);
        // 11A.5: full asset selection on a fresh successor, never an in-place mutation.
        var permittedTag = Tag.Create("Permitted " + suffix, 0, "permitted-" + suffix);
        var restrictedTag = Tag.Create("Restricted " + suffix, 0, "restricted-" + suffix);
        var inactiveTag = Tag.Create("Inactive " + suffix, 0, "inactive-" + suffix);
        inactiveTag.SetActive(false, 0);
        db.Tags.AddRange(permittedTag, restrictedTag, inactiveTag);
        await db.SaveChangesAsync(ct);
        config[$"ContentIntegration:AllowedArticleTagIds:{client}:{permittedTag.Id}"] = "true";
        config[$"ContentIntegration:AllowedArticleTagIds:{client}:{inactiveTag.Id}"] = "true";
        config[$"ContentIntegration:ExtendedMcpAssetClients:{other}"] = "true";
        var assetBase = await Link(thirdTarget.BlogId);
        using var image = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(4, 4);
        using var png = new MemoryStream();
        image.Save(png, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
        var encoded = Convert.ToBase64String(png.ToArray());
        var assetInput = thirdInput with { Revision = 4, Slug = "asset-" + suffix, IntentId = "asset-" + suffix };
        var assetRequest = new CreateOwnedArticleRevision(client, "revision-asset-" + suffix, assetBase.BlogId,
            3, assetBase.SnapshotHash, assetInput, new ArticleRevisionAssets([permittedTag.Id], encoded));
        Assert.Equal(403, (await handler.Handle(assetRequest, ct)).StatusCode);
        config[$"ContentIntegration:ExtendedMcpAssetClients:{client}"] = "true";
        config[$"ContentIntegration:ExtendedMcpRevisionClients:{other}"] = "true";
        var allowedTags = await handler.Handle(new ListAllowedArticleTags(client), ct);
        Assert.Equal(permittedTag.Id, Assert.Single(Payload(allowedTags).GetProperty("tags").EnumerateArray()).GetProperty("tag_id").GetInt32());
        Assert.Empty(Payload(await handler.Handle(new ListAllowedArticleTags(other), ct)).GetProperty("tags").EnumerateArray());
        Assert.Equal(404, (await handler.Handle(assetRequest with { ClientId = other }, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([restrictedTag.Id], encoded) }, ct)).StatusCode);
        Assert.Equal(403, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([inactiveTag.Id], encoded) }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([permittedTag.Id, permittedTag.Id], encoded) }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([], "https://example.test/x.png") }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([], Convert.ToBase64String(new byte[] { 1, 2, 3 })) }, ct)).StatusCode);
        Assert.Equal(422, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([], new string('A', ArticleAssetLimits.MaxBase64Length + 1)) }, ct)).StatusCode);
        Assert.False(await db.ArticleIntegrationLinks.AnyAsync(x => x.ClientId == client && x.Revision == 4 && x.ExternalId == assetInput.ContentId, ct));
        var assetDraft = await handler.Handle(assetRequest, ct);
        Assert.Equal(201, assetDraft.StatusCode);
        var assetTarget = await Link(Id(assetDraft));
        Assert.Equal(200, (await handler.Handle(assetRequest, ct)).StatusCode);
        Assert.Equal(409, (await handler.Handle(assetRequest with { Assets = new ArticleRevisionAssets([], encoded) }, ct)).StatusCode);
        Assert.NotNull(assetTarget.AssetTagHash);
        Assert.NotNull(assetTarget.AssetMediaHash);
        Assert.NotEqual(ArticleValidation.Snapshot(assetTarget.Blog), assetTarget.SnapshotHash);
        Assert.True(ArticleValidation.SnapshotMatches(assetTarget));
        Assert.False(assetTarget.Blog.IsActive);
        Assert.True((await Link(assetBase.BlogId)).Blog.IsActive);
        Assert.Equal(404, (await handler.Handle(new GetOwnedArticleAssets(other, assetTarget.BlogId, true), ct)).StatusCode);
        Assert.Null(await handler.Handle(new GetPublicArticleThumbnail(assetTarget.BlogId, assetTarget.AssetMediaHash!), ct));
        var assetsReceipt = Payload(await handler.Handle(new GetOwnedArticleAssets(client, assetTarget.BlogId, true), ct));
        Assert.Equal(permittedTag.Id, Assert.Single(assetsReceipt.GetProperty("tags").EnumerateArray()).GetProperty("tag_id").GetInt32());
        var thumb = assetsReceipt.GetProperty("thumbnail");
        Assert.Equal(JsonValueKind.Null, thumb.GetProperty("public_path").ValueKind);
        Assert.Equal("image/webp", thumb.GetProperty("content_type").GetString());
        var sanitized = Convert.FromBase64String(thumb.GetProperty("data_base64").GetString()!);
        Assert.Equal(assetTarget.AssetMediaHash, ArticleValidation.MediaHash(sanitized));
        Assert.Equal("RIFF", Encoding.ASCII.GetString(sanitized, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(sanitized, 8, 4));
        var assetKey = "replace-asset-" + suffix;
        var assetSigned = SignLifecycle(assetTarget, assetKey, assetBase, originalUrl, "asset-approval");
        var assetPublish = new PublishOwnedArticleRevision(client, assetKey, assetTarget.BlogId,
            Revision(assetTarget) with { Approval = assetSigned }, assetBase.BlogId, assetBase.SnapshotHash, Version(assetBase));
        // Revoked allowlist cannot authorize publication even with a valid signature.
        config[$"ContentIntegration:AllowedArticleTagIds:{client}:{permittedTag.Id}"] = "false";
        Assert.Equal(403, (await handler.Handle(assetPublish, ct)).StatusCode);
        config[$"ContentIntegration:AllowedArticleTagIds:{client}:{permittedTag.Id}"] = "true";
        // Changing a shared tag is detected by the immutable snapshot.
        var oldTagName = permittedTag.Name;
        permittedTag.Update("Edited " + suffix, 0, permittedTag.Slug);
        await db.SaveChangesAsync(ct);
        Assert.Equal(409, (await handler.Handle(assetPublish, ct)).StatusCode);
        permittedTag.Update(oldTagName, 0, permittedTag.Slug);
        await db.SaveChangesAsync(ct);
        Assert.Equal(200, (await handler.Handle(assetPublish, ct)).StatusCode);
        var served = await handler.Handle(new GetPublicArticleThumbnail(assetTarget.BlogId, assetTarget.AssetMediaHash!), ct);
        Assert.Equal(sanitized, served);
        Assert.Null(await handler.Handle(new GetPublicArticleThumbnail(assetTarget.BlogId, new string('f',64)), ct));
        Assert.Null(await handler.Handle(new GetPublicArticleThumbnail(assetBase.BlogId, assetTarget.AssetMediaHash!), ct));

        // Human legacy mutation routes cannot modify asset-managed content or tags.
        http.HttpContext!.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, author.Id.ToString()), new Claim(ClaimTypes.Role, "ContentEditor")], "legacy"));
        var blogLegacy = new BlogCommandHandler(new BlogRepository(db), null!, http, null!, null!, new ArticleIntegrationStore(db));
        Assert.True((await blogLegacy.Handle(new UpdateBlogCommand { Id = assetTarget.BlogId, TitleFa = "Forbidden edit" }, ct)).IsForbidden);
        var tagsLegacy = new BlogTagCommandHandler(new BlogTagRepository(db), http, new ArticleIntegrationStore(db));
        Assert.True((await tagsLegacy.Handle(new CreateBlogTagCommand { BlogId = assetTarget.BlogId, TagId = restrictedTag.Id }, ct)).IsForbidden);
        var tagLinkId = await db.BlogTags.Where(x => x.BlogId == assetTarget.BlogId).Select(x => x.Id).SingleAsync(ct);
        Assert.True((await tagsLegacy.Handle(new DeleteBlogTagCommand { Id = tagLinkId }, ct)).IsForbidden);
        var nextAssetInput = assetInput with { Revision = 5, Slug = "clear-" + suffix, IntentId = "clear-" + suffix };
        var clear = new CreateOwnedArticleRevision(client, "revision-clear-" + suffix, assetTarget.BlogId, 4,
            assetTarget.SnapshotHash, nextAssetInput);
        Assert.Equal(409, (await handler.Handle(clear, ct)).StatusCode);
        // Explicit empty assets remove them only from the next independently approved revision.
        clear = clear with { Assets = new ArticleRevisionAssets([]) };
        var clearDraft = await handler.Handle(clear, ct);
        Assert.Equal(201, clearDraft.StatusCode);
        var clearTarget = await Link(Id(clearDraft));
        var clearBase = await Link(assetTarget.BlogId);
        var clearKey = "replace-clear-" + suffix;
        var clearApproval = SignLifecycle(clearTarget, clearKey, clearBase, originalUrl, "clear-approval");
        Assert.Equal(200, (await handler.Handle(new PublishOwnedArticleRevision(client, clearKey, clearTarget.BlogId,
            Revision(clearTarget) with { Approval = clearApproval }, clearBase.BlogId, clearBase.SnapshotHash, Version(clearBase)), ct)).StatusCode);
        Assert.Null(await handler.Handle(new GetPublicArticleThumbnail(assetTarget.BlogId, assetTarget.AssetMediaHash!), ct));
        Assert.Equal(200, (await handler.Handle(new GetOwnedArticleAssets(client, assetTarget.BlogId, true), ct)).StatusCode);

        config[$"ContentIntegration:ExtendedMcpLifecycleClients:{client}"] = null;
        Assert.Equal(403, (await handler.Handle(firstPublish, ct)).StatusCode);
        Assert.Equal(200, (await handler.Handle(new GetArticleOperation(client, firstKey), ct)).StatusCode);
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
    public async Task Public_discovery_queries_use_only_visible_rows_and_bounded_projections()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var ct = CancellationToken.None;
        var suffix = Guid.NewGuid().ToString("N");
        var term = "discovery-" + suffix;
        var role = await db.Roles.SingleAsync(r => r.RoleName == "Customer", ct);
        var supplier = User.Create("public-discovery-fixture", term + "@example.test", "09000000008", "");
        supplier.SetRole(role, 0);
        supplier.SetSlug(term, 0);
        supplier.ChangePassword("fixture-only-password-hash", 0);
        var disabledSupplier = User.Create("hidden-supplier-fixture", term + "-hidden@example.test", "09000000008", "");
        disabledSupplier.SetRole(role, 0);
        disabledSupplier.SetSlug(term + "-hidden", 0);
        disabledSupplier.ChangePassword("fixture-only-password-hash", 0);
        disabledSupplier.SetActive(false, 0);
        var category = Category.Create(term, "", term, "", false, true, null, 0, term);
        var hiddenCategory = Category.Create(term + "-hidden", "", term + "-hidden", "", false, true, null, 0, term + "-hidden");
        hiddenCategory.SetActive(false, 0);
        var brand = Brand.Create(term, "", 0, term);
        var hiddenBrand = Brand.Create(term + "-hidden", "", 0, term + "-hidden");
        hiddenBrand.Delete(0);
        db.Users.AddRange(supplier, disabledSupplier);
        db.Categories.AddRange(category, hiddenCategory);
        db.Brands.AddRange(brand, hiddenBrand);
        await db.SaveChangesAsync(ct);
        Product Make(string part, int categoryId, int brandId) =>
            Product.Create(term + part, "description", categoryId, brandId, 0, term + part);
        var visible = Make("-visible", category.Id, brand.Id);
        var second = Make("-second", category.Id, brand.Id);
        var inactive = Make("-inactive", category.Id, brand.Id);
        inactive.SetActive(false, 0);
        var categoryHidden = Make("-category", hiddenCategory.Id, brand.Id);
        var brandHidden = Make("-brand", category.Id, hiddenBrand.Id);
        db.Products.AddRange(visible, second, inactive, categoryHidden, brandHidden);
        await db.SaveChangesAsync(ct);
        var spec = global::Domain.Entities.ProductSpecification.Create(visible.Id, "magnification", "3.5x");
        spec.SetActive(true, 0);
        var hiddenSpec = global::Domain.Entities.ProductSpecification.Create(visible.Id, "PRIVATE-SPEC", "hidden");
        hiddenSpec.SetActive(false, 0);
        var image = ProductImage.Create(visible.Id, "/uploads/products/sample.webp", true, 0, "/private/original.webp");
        var hiddenImage = ProductImage.Create(visible.Id, "/uploads/products/hidden.webp", false, 0);
        hiddenImage.Delete(0);
        db.Set<global::Domain.Entities.ProductSpecification>().AddRange(spec, hiddenSpec);
        db.Set<ProductImage>().AddRange(image, hiddenImage);
        var offer = ProductOffers.Create(visible.Id, supplier.Id, 100m, 4, supplier.Id, "magnification", "3.5x");
        var outOfStock = ProductOffers.Create(visible.Id, supplier.Id, 200m, 0, supplier.Id, "magnification", "4x");
        var disabledOffer = ProductOffers.Create(visible.Id, supplier.Id, 1m, 99, supplier.Id, "magnification", "5x");
        disabledOffer.SetActive(false, 0);
        var privateOffer = ProductOffers.Create(visible.Id, disabledSupplier.Id, 1m, 99, supplier.Id, "magnification", "6x");
        var hiddenProductOffer = ProductOffers.Create(inactive.Id, supplier.Id, 1m, 99, supplier.Id);
        db.ProductOffers.AddRange(offer, outOfStock, disabledOffer, privateOffer, hiddenProductOffer);
        var now = DateTime.UtcNow;
        var activeDiscount = Discount.Create(term, 20m, false, now.AddMinutes(-10), now.AddHours(1), 1, supplier.Id);
        var disabledDiscount = Discount.Create(term + "-disabled", 99m, false, now.AddMinutes(-10), now.AddHours(1), 100, supplier.Id);
        disabledDiscount.SetActive(false, supplier.Id);
        var expiredDiscount = Discount.Create(term + "-expired", 90m, false, now.AddDays(-2), now.AddDays(-1), 200, supplier.Id);
        db.Discounts.AddRange(activeDiscount, disabledDiscount, expiredDiscount);
        Blog Article(string part, bool published) {
            var blog = Blog.Create(term + part, "intro", new string('a', 8500), "conclusion", "excerpt", "", "",
                term + part, "intro", "body", "conclusion", "excerpt", "", "", term + part, "", supplier.Id, supplier.Id);
            blog.SetActive(published, supplier.Id);
            return blog;
        }
        var article = Article("-public", true);
        var draft = Article("-draft", false);
        var removed = Article("-deleted", true);
        removed.Delete(supplier.Id);
        db.Set<Blog>().AddRange(article, draft, removed);
        var publicSeo = SeoSetting.Create("products/" + visible.Slug, "exact", "PUBLIC-TITLE", "PUBLIC-TITLE", "public", "public", null, null, null, null, true, true, 100, "PRIVATE-SEO-NOTES", supplier.Id);
        var privateSeo = SeoSetting.Create("products/" + inactive.Slug, "exact", "PRIVATE-TITLE", null, null, null, null, null, null, null, true, true, 100, null, supplier.Id);
        db.Set<SeoSetting>().AddRange(publicSeo, privateSeo);
        await db.SaveChangesAsync(ct);
        db.Set<global::Domain.Entities.ProductOfferDiscount>().AddRange(
            global::Domain.Entities.ProductOfferDiscount.Create(offer.Id, activeDiscount.Id, supplier.Id),
            global::Domain.Entities.ProductOfferDiscount.Create(offer.Id, disabledDiscount.Id, supplier.Id),
            global::Domain.Entities.ProductOfferDiscount.Create(offer.Id, expiredDiscount.Id, supplier.Id));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var products = new ProductRepository(db);
        var productHandler = new PublicProductDiscoveryHandler(products, new ProductOfferRepository(db));
        var details = await productHandler.Handle(new GetPublicProduct(visible.Id), ct);
        Assert.True(details.Ok);
        Assert.Equal("/uploads/products/sample.webp", details.Item!.MainImage);
        Assert.DoesNotContain("private/original", JsonSerializer.Serialize(details));
        foreach (var id in new[] { inactive.Id, categoryHidden.Id, brandHidden.Id, int.MaxValue })
            Assert.Equal("not_found", (await productHandler.Handle(new GetPublicProduct(id), ct)).Error);
        Assert.True((await productHandler.Handle(new ComparePublicProducts([visible.Id, second.Id]), ct)).Ok);
        Assert.False((await productHandler.Handle(new ComparePublicProducts([visible.Id, inactive.Id]), ct)).Ok);
        Assert.False((await productHandler.Handle(new ComparePublicProducts([visible.Id, visible.Id]), ct)).Ok);
        var specs = await productHandler.Handle(new GetPublicSpecifications(visible.Id), ct);
        Assert.Equal(spec.Id, Assert.Single(specs.Items).Id);
        Assert.False((await productHandler.Handle(new GetPublicSpecifications(inactive.Id), ct)).Ok);
        var availability = await productHandler.Handle(new GetPublicAvailability(visible.Id, 0, 1), ct);
        Assert.True(availability.Ok);
        Assert.Equal(offer.Id, Assert.Single(availability.Items).Id);
        Assert.Equal(80m, availability.Items[0].PublicUnitPrice);
        Assert.True(availability.Items[0].InStock);
        Assert.Equal(offer.Id, availability.NextAfterId);
        var page2 = await productHandler.Handle(new GetPublicAvailability(visible.Id, availability.NextAfterId!.Value, 1), ct);
        Assert.Equal(outOfStock.Id, Assert.Single(page2.Items).Id);
        Assert.False(page2.Items[0].InStock);
        Assert.Null(page2.NextAfterId);
        Assert.DoesNotContain(supplier.Email, JsonSerializer.Serialize(availability));
        Assert.False((await productHandler.Handle(new GetPublicAvailability(inactive.Id), ct)).Ok);
        var publicOffers = await productHandler.Handle(new ListPublicOffers(offer.Id - 1, 20), ct);
        Assert.Contains(publicOffers.Items, x => x.Id == offer.Id);
        Assert.DoesNotContain(publicOffers.Items, x => x.Id == disabledOffer.Id || x.Id == privateOffer.Id || x.Id == hiddenProductOffer.Id);
        var taxonomy = new PublicTaxonomyHandler(new CategoryRepository(db), new BrandRepository(db));
        var categories = await taxonomy.Handle(new ListPublicCategories(category.Id - 1, 20), ct);
        Assert.Contains(categories.Items, x => x.Id == category.Id);
        Assert.DoesNotContain(categories.Items, x => x.Id == hiddenCategory.Id);
        var brands = await taxonomy.Handle(new ListPublicBrands(brand.Id - 1, 20), ct);
        Assert.Contains(brands.Items, x => x.Id == brand.Id);
        Assert.DoesNotContain(brands.Items, x => x.Id == hiddenBrand.Id);
        var articleHandler = new PublicArticleDiscoveryHandler(new BlogRepository(db));
        var found = await articleHandler.Handle(new SearchPublicArticles(term), ct);
        Assert.Equal(article.Id, Assert.Single(found.Items).Id);
        Assert.Equal("not_found", (await articleHandler.Handle(new GetPublicArticle(draft.Id), ct)).Error);
        Assert.Equal("not_found", (await articleHandler.Handle(new GetPublicArticle(removed.Id), ct)).Error);
        var firstPart = await articleHandler.Handle(new GetPublicArticle(article.Id), ct);
        Assert.Equal(8000, firstPart.Item!.Content.Length);
        Assert.Equal(8000, firstPart.Item.NextOffset);
        var next = await articleHandler.Handle(new GetPublicArticle(article.Id, "fa", 8000), ct);
        Assert.NotEmpty(next.Item!.Content);
        Assert.Null(next.Item.NextOffset);
        Assert.False((await articleHandler.Handle(new GetPublicArticle(article.Id, "fr"), ct)).Ok);
        var seo = new PublicMetadataHandler(new SeoSettingRepository(db), products, new CategoryRepository(db), new BrandRepository(db), new BlogRepository(db));
        var metadata = await seo.Handle(new GetPublicMetadata("products/" + visible.Slug), ct);
        Assert.Equal("PUBLIC-TITLE", metadata.Item!.Title);
        Assert.DoesNotContain("PRIVATE-SEO-NOTES", JsonSerializer.Serialize(metadata));
        Assert.False((await seo.Handle(new GetPublicMetadata("products/" + inactive.Slug), ct)).Ok);
        Assert.False((await seo.Handle(new GetPublicMetadata("admin/users"), ct)).Ok);
        Assert.False((await seo.Handle(new GetPublicMetadata("https://example.test/"), ct)).Ok);
        var publicFaq = Faq.Create(term, "public-answer", 1, supplier.Id);
        var hiddenFaq = Faq.Create(term + "-hidden", "private-answer", 2, supplier.Id);
        hiddenFaq.SetActive(false, supplier.Id);
        var publicShipping = ShippingMethod.Create(term, "public-shipping", 1, 10m, false, supplier.Id);
        var hiddenShipping = ShippingMethod.Create(term + "-hidden", "private-shipping", 1, 10m, false, supplier.Id);
        hiddenShipping.SetActive(false, supplier.Id);
        var publicSection = AboutSection.Create(term, 1, new AboutSectionText(null, null, "public-fa", "public-en", "body-fa", "body-en", null, null, null), supplier.Id);
        var hiddenSection = AboutSection.Create(term + "-hidden", 2, new AboutSectionText(null, null, "private-fa", "private-en", "private-body", "private-body", null, null, null), supplier.Id);
        hiddenSection.SetActive(false, supplier.Id);
        db.Set<Faq>().AddRange(publicFaq, hiddenFaq);
        db.Set<ShippingMethod>().AddRange(publicShipping, hiddenShipping);
        db.Set<AboutSection>().AddRange(publicSection, hiddenSection);
        await db.SaveChangesAsync(ct);
        var store = new PublicStoreDiscoveryHandler(new Infrastructure.Repository.ShippingMethodRepository(db), new FaqRepository(db), new AboutSectionRepository(db));
        var faqs = await store.Handle(new ListPublicFaq(publicFaq.Id - 1, 20), ct);
        Assert.Contains(faqs.Items, f => f.Id == publicFaq.Id);
        Assert.DoesNotContain(faqs.Items, f => f.Id == hiddenFaq.Id);
        var shipping = await store.Handle(new ListPublicShipping(publicShipping.Id - 1, 20), ct);
        Assert.Contains(shipping.Items, f => f.Id == publicShipping.Id && f.StoredPrice == 10m);
        Assert.DoesNotContain(shipping.Items, f => f.Id == hiddenShipping.Id);
        var sections = await store.Handle(new GetPublicStoreInfo("en", publicSection.Id - 1, 5), ct);
        Assert.Contains(sections.Items, f => f.Id == publicSection.Id && f.Title == "public-en");
        Assert.DoesNotContain(sections.Items, f => f.Id == hiddenSection.Id);
        Assert.False((await store.Handle(new GetPublicStoreInfo("fa", 0, 6), ct)).Ok);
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
