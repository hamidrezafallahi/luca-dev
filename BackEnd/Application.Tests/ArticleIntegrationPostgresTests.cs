using Application.Queries;
using Application.Capabilities.Content;
using Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;
using System.Security.Claims;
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
        blog.SetActive(false, admin.Id);
        await db.SaveChangesAsync();
        var changed = JsonSerializer.SerializeToElement((await handler.Handle(new GetArticleOperation("studio-a", publish.Key), ct)).Payload);
        Assert.Equal("changed", changed.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("url").ValueKind);
    }
}
