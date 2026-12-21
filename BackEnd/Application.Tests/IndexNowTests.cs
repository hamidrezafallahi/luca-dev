using System.Net;
using Application.Common.IndexNow;
using Application.Common.Interfaces;
using Application.Interfaces;
using Infrastructure.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Application.Tests;

public sealed class IndexNowTests
{
    private const string SiteUrl = "https://lucaloupe.ir";
    private const string Key = "luca-indexnow-test-key";

    [Fact]
    public void Canonical_localized_urls_are_accepted_and_foreign_or_private_urls_are_rejected()
    {
        Assert.True(IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, "https://lucaloupe.ir/fa/products/lens", out var product));
        Assert.Equal("https://lucaloupe.ir/fa/products/lens", product);

        Assert.False(IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, "https://example.com/fa/products/lens", out _));
        Assert.False(IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, "https://lucaloupe.ir/fa/admin/products", out _));
        Assert.False(IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, "https://lucaloupe.ir/fa/checkout", out _));
        Assert.False(IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, "https://lucaloupe.ir/products/lens", out _));
        Assert.False(IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, "https://lucaloupe.ir/fa/blog/post?utm=1", out _));
    }

    [Fact]
    public void Relative_public_paths_expand_to_both_locales_and_skip_private_routes()
    {
        var urls = IndexNowUrlPolicy.ExpandPublicUrls(SiteUrl, ["blog/hello", "fa/admin/blogs", ""]);
        Assert.Contains("https://lucaloupe.ir/fa/blog/hello", urls);
        Assert.Contains("https://lucaloupe.ir/en/blog/hello", urls);
        Assert.Contains("https://lucaloupe.ir/fa", urls);
        Assert.Contains("https://lucaloupe.ir/en", urls);
        Assert.DoesNotContain(urls, url => url.Contains("/admin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Disabled_configuration_does_not_enqueue_or_call_indexnow()
    {
        var jobs = new RecordingJobs();
        var handler = new StubHandler(HttpStatusCode.OK);
        var notifier = CreateNotifier(enabled: false, jobs, handler);

        await notifier.NotifyAsync(["products/lens"]);

        Assert.Empty(jobs.Enqueued);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Configured_notifier_enqueues_one_job_for_canonical_public_urls()
    {
        var jobs = new RecordingJobs();
        var handler = new StubHandler(HttpStatusCode.OK);
        var notifier = CreateNotifier(enabled: true, jobs, handler);

        await notifier.NotifyAsync(["products/lens", "products/lens", "fa/checkout"]);

        Assert.Single(jobs.Enqueued);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Successful_submission_is_treated_as_a_receipt_and_duplicate_urls_are_skipped()
    {
        var handler = new StubHandler(HttpStatusCode.OK);
        var service = CreateService(enabled: true, handler);
        var urls = new[] { "https://lucaloupe.ir/fa/blog/hello" };

        await service.SubmitAsync(urls);
        await service.SubmitAsync(urls);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Retryable_failures_throw_and_client_errors_do_not()
    {
        var retryHandler = new StubHandler(HttpStatusCode.TooManyRequests);
        var retryService = CreateService(enabled: true, retryHandler);
        await Assert.ThrowsAsync<IndexNowRetryableException>(() =>
            retryService.SubmitAsync(["https://lucaloupe.ir/en/blog/hello"]));

        var serverHandler = new StubHandler(HttpStatusCode.BadGateway);
        var serverService = CreateService(enabled: true, serverHandler);
        await Assert.ThrowsAsync<IndexNowRetryableException>(() =>
            serverService.SubmitAsync(["https://lucaloupe.ir/fa/products/lens"]));

        var rejectHandler = new StubHandler(HttpStatusCode.BadRequest);
        var rejectService = CreateService(enabled: true, rejectHandler);
        await rejectService.SubmitAsync(["https://lucaloupe.ir/fa/products/lens"]);
        Assert.Equal(1, rejectHandler.Calls);
    }

    [Fact]
    public async Task Unreachable_endpoint_is_retryable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("offline"));
        var service = CreateService(enabled: true, handler);
        await Assert.ThrowsAsync<IndexNowRetryableException>(() =>
            service.SubmitAsync(["https://lucaloupe.ir/fa"]));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "Accepted")]
    [InlineData(HttpStatusCode.Accepted, "Accepted")]
    [InlineData(HttpStatusCode.BadRequest, "Rejected")]
    [InlineData(HttpStatusCode.TooManyRequests, "RetryableFailure")]
    public async Task History_records_only_submitted_urls_and_actual_http_result(HttpStatusCode status, string outcome)
    {
        var history = new RecordingHistory();
        var service = CreateService(true, new StubHandler(status), history);
        var url = $"{SiteUrl}/fa/blog/example";
        var urls = new[] { url, "https://example.com/private" };
        if (outcome == "RetryableFailure")
            await Assert.ThrowsAsync<IndexNowRetryableException>(() => service.SubmitAsync(urls));
        else
            await service.SubmitAsync(urls);

        Assert.Equal(url, Assert.Single(history.Urls));
        Assert.Equal((outcome, (int?)(int)status), Assert.Single(history.Results));
    }

    [Fact]
    public async Task Internal_submission_failure_completes_the_history_record_without_http_status()
    {
        var history = new RecordingHistory();
        var handler = new StubHandler(_ => throw new InvalidOperationException("invalid request"));
        var service = CreateService(true, handler, history);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SubmitAsync([$"{SiteUrl}/fa/blog/example"]));

        Assert.Equal(("SubmissionFailed", (int?)null), Assert.Single(history.Results));
    }

    private static IndexNowNotifier CreateNotifier(bool enabled, RecordingJobs jobs, StubHandler handler) =>
        new(CreateService(enabled, handler), jobs, NullLogger<IndexNowNotifier>.Instance);

    private static IndexNowService CreateService(bool enabled, StubHandler handler, RecordingHistory? history = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IndexNow:Enabled"] = enabled ? "true" : "false",
            ["IndexNow:Key"] = Key,
            ["IndexNow:SiteUrl"] = SiteUrl,
            ["IndexNow:Endpoint"] = "https://api.indexnow.org/indexnow"
        }).Build();

        return new IndexNowService(
            new StubFactory(handler),
            config,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<IndexNowService>.Instance, history ?? new RecordingHistory());
    }

    private sealed class RecordingHistory : IIndexNowHistory
    {
        public List<string> Urls { get; } = [];
        public List<(string Status, int? HttpStatusCode)> Results { get; } = [];
        public Task<Guid> BeginAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken)
        {
            Urls.AddRange(urls);
            return Task.FromResult(Guid.NewGuid());
        }
        public Task CompleteAsync(Guid batchId, string status, int? httpStatusCode, string? errorMessage)
        {
            Results.Add((status, httpStatusCode));
            return Task.CompletedTask;
        }
        public Task<Application.Dtos.IndexNowHistoryPageDto> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingJobs : IBackgroundJobService
    {
        public List<string> Enqueued { get; } = [];
        public string Schedule<T>(System.Linq.Expressions.Expression<Func<T, Task>> methodCall, TimeSpan delay) => "scheduled";
        public string Enqueue<T>(System.Linq.Expressions.Expression<Func<T, Task>> methodCall)
        {
            Enqueued.Add(typeof(T).Name);
            return "enqueued";
        }
    }

    private sealed class StubFactory(StubHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public int Calls { get; private set; }

        public StubHandler(HttpStatusCode status)
            : this(_ => new HttpResponseMessage(status))
        {
        }

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_respond(request));
        }
    }
}
