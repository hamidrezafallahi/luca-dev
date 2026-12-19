using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Application.Common.IndexNow;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Services;

public sealed class IndexNowService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IMemoryCache cache,
    ILogger<IndexNowService> logger)
{
    public const string HttpClientName = "IndexNow";
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(2);

    public bool IsConfigured
    {
        get
        {
            if (!configuration.GetValue("IndexNow:Enabled", false))
                return false;
            if (!IndexNowUrlPolicy.IsValidKey(configuration["IndexNow:Key"]))
                return false;
            return IndexNowUrlPolicy.TryCreateSiteUri(SiteUrl, out _);
        }
    }

    public string SiteUrl =>
        configuration["IndexNow:SiteUrl"]
        ?? configuration["SeoOps:SitePublicUrl"]
        ?? configuration["NEXT_PUBLIC_SITE_URL"]
        ?? string.Empty;

    public string Endpoint =>
        string.IsNullOrWhiteSpace(configuration["IndexNow:Endpoint"])
            ? "https://api.indexnow.org/indexnow"
            : configuration["IndexNow:Endpoint"]!.Trim();

    public async Task SubmitAsync(IReadOnlyList<string> urls, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            logger.LogDebug("IndexNow is disabled or not configured; skipping notification.");
            return;
        }

        var accepted = new List<string>();
        foreach (var url in urls)
        {
            if (!IndexNowUrlPolicy.TryNormalizePublicUrl(SiteUrl, url, out var normalized))
            {
                logger.LogInformation("IndexNow skipped a non-canonical or private URL.");
                continue;
            }

            var cacheKey = "indexnow:" + normalized;
            if (cache.TryGetValue(cacheKey, out _))
                continue;

            accepted.Add(normalized);
        }

        if (accepted.Count == 0)
            return;

        if (!IndexNowUrlPolicy.TryCreateSiteUri(SiteUrl, out var site))
            return;

        var key = configuration["IndexNow:Key"]!.Trim();
        var payload = new IndexNowPayload
        {
            Host = site.Host,
            Key = key,
            KeyLocation = $"{site.GetLeftPart(UriPartial.Authority).TrimEnd('/')}/{key}.txt",
            UrlList = accepted
        };

        var client = httpClientFactory.CreateClient(HttpClientName);
        HttpResponseMessage response;
        try
        {
            response = await client.PostAsJsonAsync(Endpoint, payload, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            logger.LogWarning(ex, "IndexNow request failed for {Count} URL(s); the notification will be retried.", accepted.Count);
            throw new IndexNowRetryableException("IndexNow endpoint was unreachable.", ex);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (IndexNowUrlPolicy.IsAcceptedStatus(status))
            {
                foreach (var url in accepted)
                    cache.Set("indexnow:" + url, true, DuplicateWindow);

                logger.LogInformation(
                    "IndexNow accepted {Count} URL(s) with HTTP {StatusCode}. Acceptance is a receipt, not proof of indexing.",
                    accepted.Count,
                    status);
                return;
            }

            if (IndexNowUrlPolicy.IsRetryableStatus(status))
            {
                logger.LogWarning(
                    "IndexNow returned retryable HTTP {StatusCode} for {Count} URL(s).",
                    status,
                    accepted.Count);
                throw new IndexNowRetryableException($"IndexNow returned HTTP {status}.");
            }

            logger.LogError(
                "IndexNow rejected {Count} URL(s) with HTTP {StatusCode}. The notification will not be retried.",
                accepted.Count,
                status);
        }
    }

    private sealed class IndexNowPayload
    {
        [JsonPropertyName("host")]
        public string Host { get; set; } = string.Empty;

        [JsonPropertyName("key")]
        public string Key { get; set; } = string.Empty;

        [JsonPropertyName("keyLocation")]
        public string KeyLocation { get; set; } = string.Empty;

        [JsonPropertyName("urlList")]
        public List<string> UrlList { get; set; } = [];
    }
}
