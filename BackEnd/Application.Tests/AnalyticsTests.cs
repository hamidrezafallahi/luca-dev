using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Api.Controllers;
using Application.Analytics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Domain.Entities;
using OnlineShop.Domain.Interfaces;
using Xunit;

namespace Application.Tests;

public sealed class AnalyticsTests
{
    private static readonly DateTime Start = new(2026, 11, 10, 14, 0, 0, DateTimeKind.Utc);
    private static readonly Guid VisitorId = Guid.Parse("08f91c0a-1aee-4ee0-95b4-9dde64ade71a");

    [Fact]
    public async Task Anonymous_config_exposes_only_storefront_policy()
    {
        var repository = new FakeRepository();
        await using var app = await StartApiAsync(repository);

        using var response = await app.GetTestClient().GetAsync("/api/Analytics/config");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = body.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("enabled").GetBoolean());
        Assert.True(data.GetProperty("requireConsent").GetBoolean());
        Assert.Equal(JsonValueKind.Array, data.GetProperty("excludedPaths").ValueKind);
        Assert.False(data.TryGetProperty("retentionDays", out _));
        Assert.False(data.TryGetProperty("reportingTimeZone", out _));
    }

    [Fact]
    public async Task Anonymous_ingestion_requires_consent_when_configured()
    {
        var repository = new FakeRepository();
        await using var app = await StartApiAsync(repository);
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        var visit = Visit() with { Kind = "engagement", EngagementMs = 1000 };

        using var denied = await client.PostAsJsonAsync("/api/Analytics/events",
            new AnalyticsBatch(VisitorId, false, [visit]));
        Assert.Equal(HttpStatusCode.NoContent, denied.StatusCode);
        Assert.Empty(repository.Stored);

        using var accepted = await client.PostAsJsonAsync("/api/Analytics/events",
            new AnalyticsBatch(VisitorId, true, [visit]));
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        var snapshot = Assert.Single(repository.Stored);
        Assert.Equal(visit.VisitId, snapshot.VisitId);
        Assert.Equal(1000L, snapshot.EngagementMs);
        Assert.Equal(35, repository.Timeout);
    }

    [Theory]
    [InlineData("GET", "/api/Analytics/report")]
    [InlineData("GET", "/api/Analytics/settings")]
    [InlineData("PUT", "/api/Analytics/settings")]
    public async Task Administrative_endpoints_reject_anonymous_and_customer_requests(string method, string url)
    {
        var repository = new FakeRepository();
        await using var app = await StartApiAsync(repository);
        var client = app.GetTestClient();

        using var anonymous = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));
        using var customerRequest = new HttpRequestMessage(new HttpMethod(method), url);
        customerRequest.Headers.Add("X-Test-Role", "Customer");
        using var customer = await client.SendAsync(customerRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, customer.StatusCode);
        Assert.Equal(0, repository.SettingsReads);
        Assert.Equal(0, repository.ReportReads);
    }

    [Fact]
    public async Task Admin_report_validates_filters_before_accessing_repository()
    {
        var repository = new FakeRepository();
        await using var app = await StartApiAsync(repository);
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");

        using var unsupportedGroup = await client.GetAsync("/api/Analytics/report?groupBy=visitor");
        using var reversedDates = await client.GetAsync("/api/Analytics/report?from=2026-11-10&to=2026-11-09");

        Assert.Equal(HttpStatusCode.BadRequest, unsupportedGroup.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reversedDates.StatusCode);
        Assert.Equal(0, repository.ReportReads);

        using var valid = await client.GetAsync("/api/Analytics/report?groupBy=campaign&locale=fa&page=2&size=10");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal(1, repository.ReportReads);
        Assert.Equal("campaign", repository.LastReport?.GroupBy);
        Assert.Equal("fa", repository.LastReport?.Locale);
        Assert.Equal(2, repository.LastReport?.Page);
        Assert.Equal(10, repository.LastReport?.Size);
    }

    [Fact]
    public async Task Ingestion_rejects_purchase_data_and_tenant_override_before_writes()
    {
        var repository = new FakeRepository();
        await using var app = await StartApiAsync(repository);
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");

        using var purchase = await client.PostAsJsonAsync("/api/Analytics/events",
            new AnalyticsBatch(VisitorId, true, [Visit() with { Kind = "purchase" }]));
        using var overrideBody = new StringContent(
            JsonSerializer.Serialize(new { visitorId = VisitorId, tenantId = 42, consentGranted = true, events = new[] { Visit() } },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Encoding.UTF8, "application/json");
        using var tenantOverride = await client.PostAsync("/api/Analytics/events", overrideBody);

        Assert.Equal(HttpStatusCode.BadRequest, purchase.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tenantOverride.StatusCode);
        Assert.Empty(repository.Stored);
    }

    [Theory]
    [InlineData("/en/products/foo?secret=private")]
    [InlineData("/en/products/foo%3Fsecret=private")]
    [InlineData("/en/products/../private")]
    [InlineData("/fa/products/item")]
    public async Task Invalid_path_in_batch_rejects_all_snapshots(string path)
    {
        var repository = new FakeRepository();
        var handler = new AnalyticsHandlers(repository);

        var result = await handler.Handle(new AnalyticsIngestCommand(
            new AnalyticsBatch(VisitorId, true, [Visit(), Visit() with { Path = path }]),
            "Mozilla/5.0", "shop.example"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Empty(repository.Stored);
    }

    [Fact]
    public async Task Disabled_engagement_and_excluded_paths_apply_at_ingestion()
    {
        var repository = new FakeRepository(CreateSettings(trackEngagement: false, excluded: ["/blog"]));
        var handler = new AnalyticsHandlers(repository);

        var result = await handler.Handle(new AnalyticsIngestCommand(
            new AnalyticsBatch(VisitorId, true, [
                Visit() with { Path = "/en/admin/orders" },
                Visit() with { Path = "/en/blog/story" },
                Visit() with { EngagementMs = 9000, Kind = "exit", ReferrerHost = "www.google.com" }
            ]), "Mozilla/5.0", "shop.example"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var stored = Assert.Single(repository.Stored);
        Assert.Equal("/en/products/item", stored.Path);
        Assert.Equal("organic", stored.Channel);
        Assert.Equal(0L, stored.EngagementMs);
        Assert.True(stored.IsExit);
    }

    [Fact]
    public async Task Out_of_range_batch_size_is_rejected_without_reads()
    {
        var repository = new FakeRepository();
        var handler = new AnalyticsHandlers(repository);

        var result = await handler.Handle(new AnalyticsIngestCommand(
            new AnalyticsBatch(VisitorId, true, Enumerable.Range(0, 21).Select(_ => Visit()).ToArray()),
            "Mozilla/5.0", "shop.example"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(0, repository.SettingsReads);
        Assert.Empty(repository.Stored);
    }

    [Fact]
    public async Task Equivalent_localized_paths_and_same_origin_referrer_are_normalized()
    {
        var repository = new FakeRepository();
        var handler = new AnalyticsHandlers(repository);
        var result = await handler.Handle(new AnalyticsIngestCommand(
            new AnalyticsBatch(VisitorId, true, [
                Visit() with { Path = "/fa/products/طلا/", Locale = "fa", ReferrerHost = "SHOP.EXAMPLE" }
            ]), "Mozilla/5.0", "shop.example"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var stored = Assert.Single(repository.Stored);
        Assert.Equal("/fa/products/" + Uri.EscapeDataString("طلا"), stored.Path);
        Assert.Null(stored.ReferrerHost);
        Assert.Equal("direct", stored.Channel);
    }

    [Fact]
    public async Task Invalid_settings_leave_previous_policy_intact()
    {
        var repository = new FakeRepository();
        var handler = new AnalyticsHandlers(repository);
        var invalid = new AnalyticsSettingsDto(true, true, true, false, false, 35, 7, 30, "UTC", []);

        var result = await handler.Handle(new UpdateAnalyticsSettingsCommand(invalid), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(0, repository.SettingsWrites);
        Assert.True(repository.Settings.RequireConsent);
        Assert.Equal(90, repository.Settings.RetentionDays);
    }

    [Fact]
    public void Duplicate_and_stale_snapshots_do_not_extend_activity_or_inflate_engagement()
    {
        var visit = new AnalyticsVisit(Guid.NewGuid(), "/en", "en", null, null, null, null, null, null, null,
            "direct", Start);
        var session = new AnalyticsSession(VisitorId, Start, visit, null);
        session.Observe(visit, Start);
        var heartbeat = Start.AddSeconds(15);
        var exit = Start.AddSeconds(20);

        Assert.True(visit.ApplySnapshot(15000, false, heartbeat));
        Assert.False(visit.ApplySnapshot(15000, false, heartbeat.AddSeconds(1)));
        Assert.False(visit.ApplySnapshot(9000, false, heartbeat.AddSeconds(2)));
        Assert.Equal(heartbeat, visit.LastSeenAtUtc);
        Assert.True(visit.ApplySnapshot(18000, true, exit));
        Assert.False(visit.ApplySnapshot(18000, true, exit.AddMinutes(35)));
        Assert.Equal(18000L, visit.EngagementMs);
        Assert.Equal(exit, visit.ExitedAtUtc);
        Assert.Equal(exit, visit.LastSeenAtUtc);
        Assert.Equal(1, session.VisitCount);
    }

    [Fact]
    public void Future_engagement_is_capped_and_retry_does_not_unlock_the_unobserved_delta()
    {
        var visit = new AnalyticsVisit(Guid.NewGuid(), "/en", "en", null, null, null, null,
            null, null, null, "direct", Start);

        Assert.True(visit.ApplySnapshot(600000, false, Start));
        Assert.Equal(30000L, visit.EngagementMs);
        Assert.Equal(600000L, visit.ReportedEngagementMs);

        var later = Start.AddMinutes(1);
        Assert.False(visit.ApplySnapshot(600000, false, later));
        Assert.Equal(30000L, visit.EngagementMs);
        Assert.Equal(Start, visit.LastSeenAtUtc);

        Assert.True(visit.ApplySnapshot(610000, false, later));
        Assert.Equal(40000L, visit.EngagementMs);
        Assert.Equal(610000L, visit.ReportedEngagementMs);
    }

    [Fact]
    public void Direct_visit_keeps_previous_non_direct_attribution()
    {
        var paid = new AnalyticsVisit(Guid.NewGuid(), "/en", "en", null, null, "advert", "cpc",
            "winter", null, null, "paid", Start);
        var previous = new AnalyticsSession(VisitorId, Start, paid, null);
        previous.Observe(paid, Start);
        var nextStart = Start.AddMinutes(35);
        var direct = new AnalyticsVisit(Guid.NewGuid(), "/en/story", "en", null, null,
            null, null, null, null, null, "direct", nextStart);

        var session = new AnalyticsSession(VisitorId, nextStart, direct, previous);
        session.Observe(direct, nextStart);

        Assert.Equal("direct", session.FirstChannel);
        Assert.Equal("paid", session.LastChannel);
        Assert.Equal("winter", session.LastCampaign);
        Assert.Equal(session.Id, direct.SessionId);
        Assert.Equal(1, direct.SessionPosition);
    }

    private static AnalyticsVisitInput Visit() =>
        new(Guid.NewGuid(), "/en/products/item", "en", null, null, null, null, null, null, null, 0, "page_view");

    private static AnalyticsSettings CreateSettings(bool trackEngagement = true, string[]? excluded = null)
    {
        var settings = new AnalyticsSettings();
        settings.Configure(true, true, trackEngagement, true, true, 35, 90, 30, "UTC", excluded ?? []);
        return settings;
    }

    private static async Task<WebApplication> StartApiAsync(FakeRepository repository)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(AnalyticsController).Assembly);
        builder.Services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<AnalyticsHandlers>());
        builder.Services.AddSingleton<IAnalyticsRepository>(repository);
        builder.Services.AddSingleton<IAnalyticsReportRepository>(repository);
        builder.Services.AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter(
            AnalyticsController.IngestionLimit, configuration =>
            {
                configuration.PermitLimit = 20;
                configuration.Window = TimeSpan.FromMinutes(1);
            }));
        var app = builder.Build();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var value))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, value.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class FakeRepository(AnalyticsSettings? settings = null) : IAnalyticsRepository, IAnalyticsReportRepository
    {
        public AnalyticsSettings Settings { get; } = settings ?? CreateSettings();
        public IReadOnlyList<AnalyticsVisitSnapshot> Stored { get; private set; } = [];
        public int Timeout { get; private set; }
        public int SettingsReads { get; private set; }
        public int SettingsWrites { get; private set; }
        public int ReportReads { get; private set; }
        public AnalyticsReportFilter? LastReport { get; private set; }

        public Task<AnalyticsSettings> GetSettingsAsync(CancellationToken cancellationToken)
        {
            SettingsReads++;
            return Task.FromResult(Settings);
        }

        public Task<AnalyticsSettings> UpdateSettingsAsync(Action<AnalyticsSettings> configure,
            CancellationToken cancellationToken)
        {
            SettingsWrites++;
            configure(Settings);
            return Task.FromResult(Settings);
        }

        public Task StoreAsync(Guid visitorId, IReadOnlyList<AnalyticsVisitSnapshot> visits,
            int sessionTimeoutMinutes, CancellationToken cancellationToken)
        {
            Assert.Equal(VisitorId, visitorId);
            Stored = visits;
            Timeout = sessionTimeoutMinutes;
            return Task.CompletedTask;
        }

        public Task<AnalyticsReportResponse> GetReportAsync(AnalyticsReportFilter filter,
            CancellationToken cancellationToken)
        {
            ReportReads++;
            LastReport = filter;
            var metrics = new AnalyticsReportMetrics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            return Task.FromResult(new AnalyticsReportResponse(new DateOnly(2026, 11, 1),
                new DateOnly(2026, 11, 10), "UTC", metrics, metrics, [], [], 0));
        }
    }
}
