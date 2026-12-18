using Api.AgentInterface;
using Application.Capabilities.Content;
using Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Domain.Entities;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Repositories;
using System.Text.Json;
using Xunit;

namespace Application.Tests;

public sealed class ArticleIntegrationTestsDiscovery
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static JsonElement DraftSchema()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        return WorkloadContentTools.CreateTool(nameof(WorkloadContentTools.Draft), services).ProtocolTool.InputSchema;
    }

    [Fact]
    public void Discovery_exposes_semantic_contract_and_executable_example_without_extra_tools()
    {
        var schema = DraftSchema();
        var request = schema.GetProperty("properties").GetProperty("request");
        var input = request.GetProperty("properties").GetProperty("input");
        var fields = input.GetProperty("properties");
        Assert.Equal(ArticleValidation.Protocol, fields.GetProperty("protocol").GetProperty("const").GetString());
        Assert.Equal("draft", fields.GetProperty("status").GetProperty("const").GetString());
        Assert.Equal(1, fields.GetProperty("revision").GetProperty("minimum").GetInt32());
        Assert.Contains("64", fields.GetProperty("content_hash").GetProperty("pattern").GetString());
        Assert.Equal(200, fields.GetProperty("slug").GetProperty("maxLength").GetInt32());
        Assert.False(input.GetProperty("additionalProperties").GetBoolean());
        Assert.Contains("fa", fields.GetProperty("translations").GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        var translations = fields.GetProperty("translations");
        Assert.DoesNotContain("en", translations.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        var fa = translations.GetProperty("properties").GetProperty("fa");
        Assert.Equal("object", fa.GetProperty("type").GetString());
        foreach (var name in new[] { "title", "intro", "body", "conclusion", "meta_description" })
        {
            Assert.Contains(name, fa.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal("string", fa.GetProperty("properties").GetProperty(name).GetProperty("type").GetString());
        }
        Assert.Equal(70, fa.GetProperty("properties").GetProperty("meta_description").GetProperty("minLength").GetInt32());
        var en = translations.GetProperty("properties").GetProperty("en");
        Assert.Contains("null", en.GetProperty("type").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(1, en.GetProperty("properties").GetProperty("body").GetProperty("minLength").GetInt32());
        Assert.DoesNotContain("intro", en.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        Assert.False(en.GetProperty("properties").GetProperty("meta_description").TryGetProperty("minLength", out _));

        var example = schema.GetProperty("examples")[0];
        Assert.Equal("request", Assert.Single(example.EnumerateObject()).Name);
        var draft = example.GetProperty("request").Deserialize<McpDraftRequest>(Json)!;
        Assert.True(ArticleValidation.Key(draft.IdempotencyKey, "draft-"));
        var normalized = ArticleValidation.NormalizeDraft(draft.Input!);
        Assert.False(ArticleValidation.ToBlog(normalized, 42).IsActive);
        Assert.Throws<ArgumentException>(() => ArticleValidation.NormalizeDraft(normalized with { Protocol = "wrong" }));
        Assert.Throws<ArgumentException>(() => ArticleValidation.NormalizeDraft(normalized with { Status = "published" }));
        Assert.Throws<ArgumentException>(() => ArticleValidation.NormalizeDraft(normalized with { ContentHash = "bad" }));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<McpDraftRequest>(
            example.GetProperty("request").GetRawText().Replace("\"input\":", "\"unknown\":0,\"input\":"), Json));
    }

    [Fact]
    public void Publish_discovery_explains_trusted_approval_and_reconciliation()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var tool = WorkloadContentTools.CreateTool(nameof(WorkloadContentTools.Publish), services).ProtocolTool;
        var request = tool.InputSchema.GetProperty("properties").GetProperty("request");
        Assert.Equal(1, request.GetProperty("properties").GetProperty("article_id").GetProperty("minimum").GetInt32());
        var input = request.GetProperty("properties").GetProperty("input");
        Assert.Contains("approval", input.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("client_id", input.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        var approval = input.GetProperty("properties").GetProperty("approval").GetProperty("properties");
        Assert.Equal(64, approval.GetProperty("key_id").GetProperty("maxLength").GetInt32());
        Assert.Equal(1, approval.GetProperty("policy_revision").GetProperty("minimum").GetInt32());
        Assert.Equal("string", approval.GetProperty("draft_version").GetProperty("type").GetString());
        Assert.Equal(344, approval.GetProperty("signature").GetProperty("minLength").GetInt32());
        Assert.Equal(684, approval.GetProperty("signature").GetProperty("maxLength").GetInt32());
        var all = tool.Description + tool.InputSchema.GetRawText();
        Assert.Contains("content-approval-v2", all);
        Assert.Contains("get_operation_status", all);
        Assert.Contains("signature", all);
        Assert.Contains("snapshot_hash", all);
    }

    [ArticleIntegrationPostgresFact]
    public async Task Discovered_example_passes_real_quality_handler_and_persists_idempotently()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var target = new Npgsql.NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(target.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", target.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var suffix = Guid.NewGuid().ToString("N");
        var author = User.Create("Discovery Author", "discovery-" + suffix + "@example.test", "09000000001", "");
        author.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "ContentEditor"), 0);
        author.ChangePassword("test-only-not-a-real-password-hash", 0);
        author.SetSlug("discovery-" + suffix, 0);
        db.Users.Add(author);
        await db.SaveChangesAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ContentIntegration:Enabled"] = "true",
            ["ContentIntegration:Authors:discovery-client"] = author.Id.ToString()
        }).Build();
        var sample = DraftSchema().GetProperty("examples")[0].GetProperty("request").Deserialize<McpDraftRequest>(Json)!;
        // Only identifiers vary to keep this test repeatable in an existing disposable store.
        var input = sample.Input! with { Slug = "discovery-" + suffix, ContentId = "content-" + suffix, IntentId = "intent-" + suffix };
        var handler = new ArticleCapabilityHandler(new ArticleIntegrationStore(db), new BlogContentQualityService(new BlogRepository(db)), config);
        var command = new CreateArticleDraft("discovery-client", "draft-" + suffix, input);
        var created = await handler.Handle(command, CancellationToken.None);
        Assert.Equal(201, created.StatusCode);
        var receipt = JsonSerializer.SerializeToElement(created.Payload);
        var id = int.Parse(receipt.GetProperty("id").GetString()!);
        Assert.False((await db.Blogs.SingleAsync(x => x.Id == id)).IsActive);
        Assert.Equal(200, (await handler.Handle(command, CancellationToken.None)).StatusCode);
        Assert.Equal(1, await db.Blogs.CountAsync(x => x.Slug == input.Slug));
    }
}
