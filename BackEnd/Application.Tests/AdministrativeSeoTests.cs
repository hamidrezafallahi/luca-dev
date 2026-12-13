using Application.Analytics;
using Application.Capabilities.Administration;
using Application.Capabilities.Content;
using Infrastructure.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using OnlineShop.Infrastructure.Analytics;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Repositories;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Application.Tests;

public sealed class AdministrativeSeoTests
{
    [ArticleIntegrationPostgresFact]
    public async Task Administrative_reports_reuse_real_services_without_disclosing_drafts_or_raw_analytics()
    {
        var connection = Environment.GetEnvironmentVariable("T05_CONTENT_TEST_CONNECTION")!;
        var parsed = new NpgsqlConnectionStringBuilder(connection);
        Assert.Contains(parsed.Host, new[] { "127.0.0.1", "localhost" });
        Assert.Equal("studio_content_ci", parsed.Database);
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        await using var db = new AppDbContext(options);
        var suffix = Guid.NewGuid().ToString("N");
        var client = "admin-seo-" + suffix;
        var author = User.Create("SEO Fixture", "seo-" + suffix + "@example.test", "09000000004", "");
        author.SetRole(await db.Roles.SingleAsync(r => r.RoleName == "ContentEditor"), 0);
        author.ChangePassword("test-only-not-a-real-password-hash", 0);
        author.SetSlug("seo-" + suffix, 0);
        db.Users.Add(author);
        await db.SaveChangesAsync();
        var publicInput = ArticleIntegrationTests.Draft("seo-live-" + suffix);
        var draftInput = ArticleIntegrationTests.Draft("seo-private-" + suffix);
        var live = ArticleValidation.ToBlog(ArticleValidation.NormalizeDraft(publicInput), author.Id);
        var draft = ArticleValidation.ToBlog(ArticleValidation.NormalizeDraft(draftInput), author.Id);
        live.SetActive(true, 0);
        live.Update(0, titleFa: "SEO", metaDescriptionFa: "");
        db.Blogs.AddRange(live, draft);
        await db.SaveChangesAsync();
        db.Entry(live).Property(x => x.UpdatedAt).CurrentValue = DateTime.UtcNow.AddDays(-800);
        await db.SaveChangesAsync();
        var settings = SeoSetting.Create("seo-fixture-" + suffix, "exact", "Fixture", null, null, null, null, null,
            null, null, true, true, int.MaxValue, "PRIVATE_NOTE_FIXTURE", 0);
        db.Set<SeoSetting>().Add(settings);
        await db.SaveChangesAsync();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ContentIntegration:Enabled"] = "true",
            ["AgentInterface:ServiceEnabled"] = "true",
            [$"ServiceIdentity:WorkloadMcpClients:{client}"] = "true",
            ["SeoOps:SitePublicUrl"] = "https://site.example.test",
            ["SeoOps:ApiPublicUrl"] = "https://api.example.test"
        }).Build();
        using var probe = new FakeProbe();
        var seo = new SeoOpsService(new BlogRepository(db), new ProductRepository(db),
            new CategoryRepository(db), new BrandRepository(db), probe, config, NullLogger<SeoOpsService>.Instance);
        var services = new ServiceCollection();
        services.AddMediatR(o =>
        {
            o.TypeEvaluator = type => type == typeof(SeoSettingQueryHandler) || type == typeof(GetAnalyticsReportQueryHandler);
            o.RegisterServicesFromAssemblyContaining<GetAnalyticsReportQueryHandler>();
        });
        services.AddSingleton<ISeoSettingRepository>(new SeoSettingRepository(db));
        services.AddSingleton<IEntityConfigRepository>(new EntityConfigRepository(db));
        services.AddSingleton<IAnalyticsReportRepository>(new AnalyticsReportRepository(db));
        using var provider = services.BuildServiceProvider();
        var handler = new AdministrativeSeoHandler(seo, provider.GetRequiredService<ISender>(), config);
        var ct = CancellationToken.None;
        var inventory = new GetAdministrativeSeoReport(client, AdministrativeSeoKind.Inventory);
        Assert.Equal(403, (await handler.Handle(inventory, ct)).StatusCode);
        config[$"AgentInterface:AdministrativeSeoClients:{client}"] = "true";
        Assert.Equal(422, (await handler.Handle(inventory with { Take = 21 }, ct)).StatusCode);
        var snapshot = await handler.Handle(inventory, ct);
        Assert.Equal(200, snapshot.StatusCode);
        var json = JsonSerializer.SerializeToElement(snapshot.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(json.GetProperty("activeBlogs").GetInt32() >= 1);
        Assert.True(json.GetProperty("inactiveBlogs").GetInt32() >= 1);
        Assert.DoesNotContain(draft.Slug, json.GetRawText());
        Assert.False(json.TryGetProperty("recentInactiveDrafts", out _));
        var meta = await handler.Handle(inventory with { Kind = AdministrativeSeoKind.MetaAudit, Take = 30 }, ct);
        Assert.Equal(200, meta.StatusCode);
        Assert.DoesNotContain(draft.Slug, JsonSerializer.Serialize(meta.Payload));
        var refresh = await handler.Handle(inventory with { Kind = AdministrativeSeoKind.Refresh }, ct);
        Assert.Equal(200, refresh.StatusCode);
        Assert.DoesNotContain(draft.Slug, JsonSerializer.Serialize(refresh.Payload));
        Assert.Equal(404, (await handler.Handle(inventory with { Kind = AdministrativeSeoKind.InternalLinks, BlogId = draft.Id }, ct)).StatusCode);
        Assert.Equal(200, (await handler.Handle(inventory with { Kind = AdministrativeSeoKind.InternalLinks, BlogId = live.Id }, ct)).StatusCode);
        var settingsResult = await handler.Handle(inventory with { Kind = AdministrativeSeoKind.Settings, Take = 1 }, ct);
        Assert.Equal(200, settingsResult.StatusCode);
        var settingsJson = JsonSerializer.Serialize(settingsResult.Payload);
        Assert.Contains(settings.RoutePath, settingsJson);
        Assert.DoesNotContain("PRIVATE_NOTE_FIXTURE", settingsJson);
        var health = inventory with { Kind = AdministrativeSeoKind.Health };
        Assert.Equal(403, (await handler.Handle(health, ct)).StatusCode);
        Assert.Empty(probe.Targets);
        config[$"AgentInterface:AdministrativeSeoProbeClients:{client}"] = "true";
        var healthResult = await handler.Handle(health, ct);
        Assert.Equal(200, healthResult.StatusCode);
        Assert.Equal(7, probe.Targets.Count);
        Assert.All(probe.Targets, x => Assert.Contains(x.Host, new[] { "site.example.test", "api.example.test" }));
        Assert.DoesNotContain("example.test", JsonSerializer.Serialize(healthResult.Payload));

        var analytics = inventory with { Kind = AdministrativeSeoKind.Analytics,
            From = new DateOnly(2026, 1, 1), ToExclusive = new DateOnly(2026, 1, 4) };
        Assert.Equal(403, (await handler.Handle(analytics, ct)).StatusCode);
        config[$"AgentInterface:AdministrativeAnalyticsClients:{client}"] = "true";
        Assert.Equal(422, (await handler.Handle(analytics with { ToExclusive = new DateOnly(2026, 5, 1) }, ct)).StatusCode);
        var summary = await handler.Handle(analytics, ct);
        Assert.Equal(200, summary.StatusCode);
        var analyticsJson = JsonSerializer.SerializeToElement(summary.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(3, analyticsJson.GetProperty("daily").GetArrayLength());
        Assert.True(analyticsJson.TryGetProperty("totals", out _));
        Assert.False(analyticsJson.TryGetProperty("rows", out _));
        config[$"AgentInterface:AdministrativeSeoClients:{client}"] = null;
        Assert.Equal(403, (await handler.Handle(analytics, ct)).StatusCode);
    }

    private sealed class FakeProbe : HttpMessageHandler, IHttpClientFactory
    {
        public List<Uri> Targets { get; } = [];
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Targets.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
